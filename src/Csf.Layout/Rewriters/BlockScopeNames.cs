using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Rewriters;

/// <summary>
/// What a name in a block can mean, from syntax alone: which variables the block itself
/// declares, and whether a mention of a name reaches out to the block or means something else.
/// </summary>
internal static class BlockScopeNames
{
    /// <summary>
    /// The mentions in <paramref name="part"/>, a statement of a block, of the names in
    /// <paramref name="names"/> that can mean what the block declares under that name.
    /// </summary>
    public static IEnumerable<IdentifierNameSyntax> MentionsOf(
        IReadOnlySet<string> names,
        StatementSyntax part)
        => part
            .DescendantNodes()
            .OfType<IdentifierNameSyntax>()
            .Where(
                identifier => names.Contains(
                    identifier
                        .Identifier
                        .ValueText)
                    && !IsMemberOrLabelName(identifier)
                    && !IsHidden(
                        identifier,
                        part));

    // The name after a dot, `?.`, `->` or `::`, of a named argument, of a member an
    // initializer or a pattern names, or of a label.
    private static bool IsMemberOrLabelName(
        IdentifierNameSyntax identifier)
        => identifier.Parent switch
        {
            MemberAccessExpressionSyntax access
                when access.Name == identifier
                => true,
            MemberAccessExpressionSyntax access => IsPatternPath(access),
            MemberBindingExpressionSyntax => true,
            QualifiedNameSyntax => true,
            AliasQualifiedNameSyntax => true,
            NameColonSyntax => true,
            NameEqualsSyntax => true,
            GotoStatementSyntax @goto => @goto.IsKind(SyntaxKind.GotoStatement),
            AssignmentExpressionSyntax assignment => assignment.Left
                == identifier
                && assignment.Parent is InitializerExpressionSyntax initializer
                && (initializer.IsKind(SyntaxKind.ObjectInitializerExpression)
                    || initializer.IsKind(
                        SyntaxKind.WithInitializerExpression)),
            _ => false,
        };

    // `{ Customer.Name: "x" }`: every name before the colon is a member's.
    private static bool IsPatternPath(
        ExpressionSyntax expression)
    {
        while (expression.Parent is MemberAccessExpressionSyntax outer)
        {
            expression
                = outer;
        }

        return expression.Parent is ExpressionColonSyntax;
    }

    // Whether a scope inside `part` that holds the identifier declares its name again, as a
    // lambda's or a local function's parameters and locals may.
    private static bool IsHidden(
        IdentifierNameSyntax identifier,
        StatementSyntax part)
    {
        var name
            = identifier
                .Identifier
                .ValueText;

        SyntaxNode inner
            = identifier;

        while (inner != part)
        {
            var node
                = inner.Parent!;

            // What a loop iterates over and what a switch looks at stand outside the scope
            // of what the loop and the sections declare.
            var isOutside
                = node is CommonForEachStatementSyntax loop
                && loop.Expression == inner
                || node is SwitchStatementSyntax
                    && inner is not SwitchSectionSyntax;

            if (!isOutside
                && Declares(
                    name,
                    node))
            {
                return true;
            }

            inner
                = node;
        }

        return false;
    }

    private static bool Declares(
        string name,
        SyntaxNode scope)
        => ParameterNames(scope)
            .Contains(name)
        || (IsScope(scope)
            || scope is SwitchStatementSyntax)
            && scope
                .DescendantNodesAndSelf()
                .Any(
                    node => DeclaredName(node)
                        == name
                        && ScopeOf(node)
                            == scope);

    private static IEnumerable<string> ParameterNames(
        SyntaxNode node)
        => node switch
        {
            LocalFunctionStatementSyntax function => function
                .ParameterList
                .Parameters
                .Select(
                    parameter => parameter
                        .Identifier
                        .ValueText)
                .Concat(
                    function.TypeParameterList
                        ?.Parameters
                        .Select(
                            parameter => parameter
                                .Identifier
                                .ValueText)
                        ?? []),
            SimpleLambdaExpressionSyntax lambda
                =>
                [
                    lambda
                        .Parameter
                        .Identifier
                        .ValueText,
                ],
            ParenthesizedLambdaExpressionSyntax lambda => lambda
                .ParameterList
                .Parameters
                .Select(
                    parameter => parameter
                        .Identifier
                        .ValueText),
            AnonymousMethodExpressionSyntax method => method.ParameterList
                ?.Parameters
                .Select(
                    parameter => parameter
                        .Identifier
                        .ValueText)
                ?? [],
            _ => [],
        };

    /// <summary>
    /// The variables whose scope is <paramref name="block"/> itself and that
    /// <paramref name="statement"/>, one of its statements, declares: a local or
    /// <c>const</c>, and an <c>out var</c>, pattern or deconstruction variable that is not
    /// confined to a part of the statement.
    /// </summary>
    public static IEnumerable<string> VariablesDeclaredBy(
        BlockSyntax block,
        StatementSyntax statement)
        => statement
            .DescendantNodesAndSelf()
            .Where(
                node => node is VariableDeclaratorSyntax
                    or SingleVariableDesignationSyntax
                    && ScopeOf(node)
                        == block)
            .Select(
                node => DeclaredName(node)!);

    // The node a declaration's name is in scope in.
    private static SyntaxNode? ScopeOf(
        SyntaxNode declaration)
    {
        if (declaration is ForEachStatementSyntax)
        {
            return declaration;
        }

        for (var node = declaration.Parent;
             node is not null;
             node = node.Parent)
        {
            if (node is SwitchSectionSyntax)
            {
                return node.Parent;
            }

            if (IsScope(node))
            {
                return node;
            }
        }

        return null;
    }

    // An `if`, `lock` or `switch` header and a plain statement hand their variables to the
    // block they stand in; a statement that is not in a block keeps them.
    private static bool IsScope(
        SyntaxNode node)
        => node is BlockSyntax
        or AnonymousFunctionExpressionSyntax
        or LocalFunctionStatementSyntax
        or ForStatementSyntax
        or CommonForEachStatementSyntax
        or WhileStatementSyntax
        or DoStatementSyntax
        or UsingStatementSyntax
        or FixedStatementSyntax
        or CatchClauseSyntax
        or SwitchExpressionArmSyntax
        or SelectOrGroupClauseSyntax
        || node is QueryClauseSyntax && node.Parent is not QueryExpressionSyntax
        || node is StatementSyntax
            && node.Parent is StatementSyntax
                and not (BlockSyntax or LabeledStatementSyntax)
        || node is StatementSyntax && node.Parent is ElseClauseSyntax;

    private static string? DeclaredName(
        SyntaxNode node)
        => node switch
        {
            VariableDeclaratorSyntax variable => variable
                .Identifier
                .ValueText,
            SingleVariableDesignationSyntax designation => designation
                .Identifier
                .ValueText,
            LocalFunctionStatementSyntax function => function
                .Identifier
                .ValueText,
            ForEachStatementSyntax loop => loop
                .Identifier
                .ValueText,
            CatchDeclarationSyntax caught => caught
                .Identifier
                .ValueText,
            _ => null,
        };
}
