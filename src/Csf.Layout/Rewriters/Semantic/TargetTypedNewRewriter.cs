using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using static Microsoft.CodeAnalysis.CSharp.SyntaxFactory;

namespace Csf.Layout.Rewriters.Semantic;

/// <summary>
/// Folds <c>T x = new T(args) { init }</c> into <c>T x = new(args) { init }</c> (spec § 12),
/// and moves the created type of <c>var x = new T()</c> onto the declaration so both forms
/// converge on <c>T x = new()</c>. Target-typed <c>new</c> is a C# 9 feature, so the rule is
/// language-version gated in <see cref="SemanticRewriterPipeline.Build"/>.
/// </summary>
/// <remarks>
/// <para>
/// <c>new()</c> target-types to the declared type, so the fold needs type equality, not
/// assignability: <c>IList&lt;int&gt; x = new List&lt;int&gt;()</c> would target-type to an
/// interface (CS0144) and <c>Base b = new Derived()</c> would construct a different object.
/// An unresolved type on either side keeps the creation. The implicit form needs
/// parentheses even with a brace initializer, since <c>new { init }</c> is an anonymous
/// object, so an empty argument list is supplied when the original has none.
/// </para>
/// <para>
/// Where nullable annotations are on, <c>var x = new T()</c> declares <c>T? x</c> but
/// <c>T x = new()</c> a non-nullable <c>x</c>, so a later write of a possibly-null value
/// becomes CS8600, an error under <c>TreatWarningsAsErrors</c>. A <c>var</c> local that is
/// written after its declaration therefore keeps <c>var</c>, unless its type is a struct.
/// The guard does not ask whether annotations are on: in file-only mode and in the daemon
/// csf does not know the project's <c>Nullable</c> setting.
/// </para>
/// </remarks>
public sealed class TargetTypedNewRewriter
    : TargetTypedInitializerFolder<ObjectCreationExpressionSyntax>
{
    public TargetTypedNewRewriter(
        SemanticModel model)
        : base(
            model) { }

    // A fresh `new` token: the original keyword's trailing space separated it from the type,
    // but the implicit form glues the keyword to `(`.
    protected override ExpressionSyntax FoldToTargetTyped(
        ObjectCreationExpressionSyntax value)
    {
        var argumentListSyntax
            = value
                .ArgumentList
                ?? ArgumentList();

        return ImplicitObjectCreationExpression(
            Token(
                SyntaxKind.NewKeyword),
            argumentListSyntax,
            value
                .Initializer)
            .WithTriviaFrom(
                value);
    }

    // Only an explicit object creation has a type to move onto the declaration; an array or
    // anonymous-object initializer (whose type cannot be named) leaves `var` in place.
    protected override VariableDeclarationSyntax FoldVarDeclaration(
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

        if (IsNullableLocalWrittenLater(
            node
                .Variables[0],
            objectCreation))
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
                        node
                            .Type))
            .WithVariables(
                SingletonSeparatedList(
                    variableDeclaratorSyntax
                        .WithInitializer(
                            variableDeclaratorSyntax
                                .Initializer!
                                .WithValue(
                                    FoldToTargetTyped(
                                        objectCreation)))));
    }

    // The name and write-position checks come before GetSymbolInfo so that only plausible
    // identifiers pay for binding.
    private bool IsNullableLocalWrittenLater(
        VariableDeclaratorSyntax declarator,
        ObjectCreationExpressionSyntax objectCreation)
    {
        if (Model
                .GetTypeInfo(
                    objectCreation)
                .Type is
            {
                IsValueType: true
            })
        {
            return false;
        }

        if (Model
                .GetDeclaredSymbol(
                    declarator) is not ILocalSymbol local)
        {
            return true;
        }

        var scope
            = declarator
                .Ancestors()
                .FirstOrDefault(
                    ancestor => ancestor is MemberDeclarationSyntax
                        and not GlobalStatementSyntax
                        || ancestor is CompilationUnitSyntax)
                ?? declarator
                    .SyntaxTree
                    .GetRoot();

        return scope
            .DescendantNodes()
            .OfType<IdentifierNameSyntax>()
            .Any(
                identifier => identifier.Identifier.ValueText == local.Name
                    && IsWrittenTo(
                        identifier)
                    && SymbolEqualityComparer
                        .Default
                        .Equals(
                            Model
                                .GetSymbolInfo(
                                    identifier)
                                .Symbol,
                            local));
    }

    // `&local` counts as a write: a pointer can store through it.
    private static bool IsWrittenTo(
        ExpressionSyntax expression)
    {
        SyntaxNode current
            = expression;

        while (true)
        {
            switch (current
                .Parent)
            {
                case ParenthesizedExpressionSyntax parenthesized:
                {
                    current
                        = parenthesized;

                    continue;
                }
                case ArgumentSyntax
                    {
                        Parent: TupleExpressionSyntax tuple
                    }:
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

    protected override bool MatchesDeclaredType(
        TypeSyntax declaredType,
        ObjectCreationExpressionSyntax value)
    {
        var createdType
            = Model
                .GetTypeInfo(
                    value)
                .Type;

        var declaredTypeSymbol
            = Model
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
}
