using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using static Microsoft.CodeAnalysis.CSharp.SyntaxFactory;

namespace Csf.Layout.Rewriters.Semantic;

/// <summary>
/// Folds an explicitly-typed object creation in a variable declaration whose created type
/// is the declared type — <c>List&lt;int&gt; x = new List&lt;int&gt;()</c> →
/// <c>List&lt;int&gt; x = new()</c> (and <c>new T(args) { init }</c> →
/// <c>new(args) { init }</c>). The declared type already states the type; repeating it on
/// the right is noise. Target-typed <c>new</c> is a C# 9 feature (this rewriter is gated
/// in <see cref="SemanticRewriterPipeline.Build"/>).
/// </summary>
/// <remarks>
/// <para>
/// CORRECTNESS CRUX — type EQUALITY, not assignability. <c>new()</c> target-types to the
/// <em>declared</em> type, so the fold is sound only when the created type EXACTLY equals
/// the declared type. <c>List&lt;int&gt; x = new List&lt;int&gt;()</c> is safe, but
/// <c>IList&lt;int&gt; x = new List&lt;int&gt;()</c> must be KEPT — <c>new()</c> would
/// target-type to the interface <c>IList&lt;int&gt;</c>, which has no constructor (CS0144).
/// Likewise <c>Base b = new Derived()</c> is KEPT: created <c>Derived</c> ≠ declared
/// <c>Base</c>, and <c>new()</c> would construct a <c>Base</c> — a different object.
/// Equality is proven through the <see cref="SemanticModel"/> via
/// <see cref="SymbolEqualityComparer.Default"/> (both type symbols non-null); any mismatch
/// or unresolved type KEEPS the creation.
/// </para>
/// <para>
/// SCOPE: a <see cref="VariableDeclarationSyntax"/> — locals AND fields. csf's house style
/// for an object-creation declaration is <c>T x = new()</c>, so this normalises BOTH forms:
/// an EXPLICIT type whose initializer is <c>new T()</c> matching it is folded
/// (<c>List&lt;int&gt; x = new List&lt;int&gt;()</c> → <c>… = new()</c>), and a <c>var</c>
/// declaration whose initializer is <c>new T()</c> has the created type moved onto the
/// declaration (<c>var x = new List&lt;int&gt;()</c> → <c>List&lt;int&gt; x = new()</c>), so the
/// two forms CONVERGE on <c>T x = new()</c>. A <c>var</c> local the code writes to again keeps
/// <c>var</c> (NULLABILITY GUARD below). Under C# &lt; 9 the whole rewriter is gated off, so
/// such declarations fall back to <c>var x = new T()</c> via <c>VarVsExplicitRewriter</c>.
/// Argument, return, and assignment contexts are out of scope (overload / inference nuance).
/// Each variator of an explicit multi-variable declaration is checked independently; a
/// <c>var</c> declaration is only ever single-variator.
/// </para>
/// <para>
/// An <c>ObjectCreationExpressionSyntax</c> may carry a brace initializer with no argument
/// list (<c>new T { init }</c>); the implicit form requires parentheses
/// (<c>new() { init }</c>, since <c>new { init }</c> is an anonymous object), so an empty
/// argument list is supplied when the original has none.
/// </para>
/// <para>
/// NULLABILITY GUARD: where nullable annotations are on, <c>var x = new T()</c> declares
/// <c>T? x</c>, and <c>T x = new()</c> a non-nullable <c>x</c>. A later write of a value that
/// may be null (<c>x = x.Parent</c>, <c>x = null</c> in a lambda, a <c>ref</c> or
/// <c>out</c> argument, a deconstruction) is then a CS8600 warning, an error under
/// <c>TreatWarningsAsErrors</c>. So a <c>var</c> local that is written after its
/// declaration keeps <c>var</c>, unless its type is a struct (<c>var</c> declares exactly a
/// struct type). The guard does not ask whether annotations are on: in file-only mode and
/// in the daemon csf does not know the project's <c>Nullable</c> setting.
/// </para>
/// </remarks>
public sealed class TargetTypedNewRewriter
    : CSharpSyntaxRewriter
{
    private readonly SemanticModel _model;

    public TargetTypedNewRewriter(
        SemanticModel model)
    {
        ArgumentNullException
            .ThrowIfNull(
                model);

        _model
            = model;
    }

    public override SyntaxNode? VisitVariableDeclaration(
        VariableDeclarationSyntax node)
    {
        var variableDeclarationSyntax
            = (VariableDeclarationSyntax)base
                .VisitVariableDeclaration(
                    node)!;

        // `var x = new T()` is normalised to `T x = new()`: the created type is moved onto
        // the declaration so the creation can drop it. (The SemanticModel is bound to the
        // pre-pass tree, so type queries read `node`.)
        if (node.Type.IsVar)
        {
            return FoldVarDeclaration(
                node,
                variableDeclarationSyntax);
        }

        // Each variator is checked independently against the shared declared type: only the
        // initializers whose `new T()` matches the type are folded. The original `node` is
        // read for type queries (the visited copy is detached from the SemanticModel); the
        // folded value is spliced into the visited declarator so any inner rewrites survive.
        var variableDeclaratorSyntaxes
            = variableDeclarationSyntax
                .Variables
                .Select(
                    (visitedDeclarator, index) =>
                        FoldDeclarator(
                            node.Type,
                            node
                                .Variables[index],
                            visitedDeclarator));

        return variableDeclarationSyntax
            .WithVariables(
                SeparatedList(
                    variableDeclaratorSyntaxes,
                    variableDeclarationSyntax
                        .Variables
                        .GetSeparators()));
    }

    // `var x = new T(args)` → `T x = new(args)`: `var` infers the created type, so moving
    // that type onto the declaration and dropping it from the (now implicit) creation makes
    // the `var` and explicit forms CONVERGE on `T x = new()`. A local written after its
    // declaration keeps `var` (the nullability guard in the class remarks). Only a
    // single-variator `var` whose initializer is an explicit object
    // creation qualifies: `var` with several declarators must share one inferred type, and a
    // non-`new` / array / anonymous-object initializer has no explicit type to move (an
    // anonymous type cannot be named, so `var` must stay).
    private VariableDeclarationSyntax FoldVarDeclaration(
        VariableDeclarationSyntax node,
        VariableDeclarationSyntax visitedDeclaration)
    {
        if (node
                .Variables
                .Count is not 1)
        {
            return visitedDeclaration;
        }

        if (node
                .Variables[0]
                .Initializer is not
            {
                Value: ObjectCreationExpressionSyntax objectCreation
            })
        {
            return visitedDeclaration;
        }

        if (IsNullableLocalWrittenLater(node.Variables[0], objectCreation))
        {
            return visitedDeclaration;
        }

        var variableDeclaratorSyntax
            = visitedDeclaration
                .Variables[0];

        return visitedDeclaration
            .WithType(
                objectCreation
                    .Type
                    .WithTriviaFrom(
                        node.Type))
            .WithVariables(
                SingletonSeparatedList(
                    variableDeclaratorSyntax
                        .WithInitializer(
                            variableDeclaratorSyntax
                                .Initializer!
                                .WithValue(
                                    BuildImplicitCreation(
                                        objectCreation)))));
    }

    // Whether the `var` local `declarator` declares may hold null later: its type is not
    // known to be a struct, and some code in the member writes to it after the declaration.
    // Only identifiers named like the local and standing where a value is stored are bound.
    private bool IsNullableLocalWrittenLater(
        VariableDeclaratorSyntax declarator,
        ObjectCreationExpressionSyntax objectCreation)
    {
        if (_model
                .GetTypeInfo(
                    objectCreation)
                .Type is
            {
                IsValueType: true
            })
        {
            return false;
        }

        if (_model
                .GetDeclaredSymbol(
                    declarator) is not ILocalSymbol local)
        {
            return true;
        }

        var scope
            = declarator
                .Ancestors()
                .FirstOrDefault(
                    ancestor =>
                        ancestor is MemberDeclarationSyntax
                            and not GlobalStatementSyntax
                        || ancestor is CompilationUnitSyntax)
                ?? declarator
                    .SyntaxTree
                    .GetRoot();

        return scope
            .DescendantNodes()
            .OfType<IdentifierNameSyntax>()
            .Any(
                identifier =>
                    identifier.Identifier.ValueText == local.Name
                    && IsWrittenTo(
                        identifier)
                    && SymbolEqualityComparer
                        .Default
                        .Equals(
                            _model
                                .GetSymbolInfo(
                                    identifier)
                                .Symbol,
                            local));
    }

    // Whether `expression` stands where a value is stored: the left of an assignment (any
    // operator, through parentheses and the tuples of a deconstruction), `++`/`--`, the
    // operand of `&` (a pointer can write through it), a `ref`/`out`/`in` argument, or a
    // `ref` expression.
    private static bool IsWrittenTo(
        ExpressionSyntax expression)
    {
        SyntaxNode current
            = expression;

        while (true)
        {
            switch (current.Parent)
            {
                case ParenthesizedExpressionSyntax parenthesized:
                {
                    current
                        = parenthesized;

                    continue;
                }
                case ArgumentSyntax { Parent: TupleExpressionSyntax tuple }:
                {
                    current
                        = tuple;

                    continue;
                }
                case ArgumentSyntax argument:
                {
                    return !argument
                        .RefKindKeyword
                        .IsKind(
                            SyntaxKind.None);
                }
                case AssignmentExpressionSyntax assignment:
                {
                    return assignment.Left == current;
                }
                case PrefixUnaryExpressionSyntax prefix:
                {
                    return prefix
                        .Kind() is SyntaxKind.PreIncrementExpression
                            or SyntaxKind.PreDecrementExpression
                            or SyntaxKind.AddressOfExpression;
                }
                case PostfixUnaryExpressionSyntax postfix:
                {
                    return postfix
                        .Kind() is SyntaxKind.PostIncrementExpression
                            or SyntaxKind.PostDecrementExpression;
                }
                case RefExpressionSyntax:
                {
                    return true;
                }
                default:
                {
                    return false;
                }
            }
        }
    }

    private VariableDeclaratorSyntax FoldDeclarator(
        TypeSyntax declaredType,
        VariableDeclaratorSyntax originalDeclarator,
        VariableDeclaratorSyntax visitedDeclarator)
    {
        if (originalDeclarator
                .Initializer is not
            {
                Value: ObjectCreationExpressionSyntax objectCreation
            })
        {
            return visitedDeclarator;
        }

        if (!CreatedTypeEqualsDeclaredType(
            declaredType,
            objectCreation))
        {
            return visitedDeclarator;
        }

        return visitedDeclarator
            .WithInitializer(
                visitedDeclarator
                    .Initializer!
                    .WithValue(
                        BuildImplicitCreation(
                            objectCreation)));
    }

    // The fold is sound only when the created type EXACTLY equals the declared type — see
    // the type-equality crux in the class remarks. Both types are resolved through the
    // SemanticModel; an unresolved (null) type on either side KEEPS the creation.
    private bool CreatedTypeEqualsDeclaredType(
        TypeSyntax declaredType,
        ObjectCreationExpressionSyntax objectCreation)
    {
        var createdType
            = _model
                .GetTypeInfo(
                    objectCreation)
                .Type;

        var declaredTypeSymbol
            = _model
                .GetTypeInfo(
                    declaredType)
                .Type;

        if (createdType is null
            || declaredTypeSymbol is null)
        {
            return false;
        }

        return SymbolEqualityComparer
            .Default
            .Equals(
                createdType,
                declaredTypeSymbol);
    }

    // Builds the `new(args) { init }` replacement, carrying over the original creation's
    // argument list (an empty `()` when the original had only a brace initializer), its
    // brace initializer, and its OUTER trivia (leading on the `new` keyword, trailing on
    // the whole node) so surrounding spacing and comments survive. The `new` keyword's
    // OWN trailing trivia is dropped: in the explicit form it was the space before the
    // type (`new List`), but the implicit form glues the keyword straight to `(`
    // (`new(args)`). The Doc renderer re-derives internal layout regardless.
    private static ImplicitObjectCreationExpressionSyntax BuildImplicitCreation(
        ObjectCreationExpressionSyntax objectCreation)
    {
        var argumentListSyntax
            = objectCreation
                .ArgumentList
                ?? ArgumentList();

        return ImplicitObjectCreationExpression(
            Token(
                SyntaxKind.NewKeyword),
            argumentListSyntax,
            objectCreation.Initializer)
            .WithTriviaFrom(
                objectCreation);
    }
}
