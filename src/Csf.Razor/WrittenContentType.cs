using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Razor;

/// <summary>
/// Whether a view's C# gives the response a type that is not HTML: a script, a style sheet, JSON,
/// a calendar. The tags in such a view are text, whatever their names. A type that no string says
/// is not known (csf's spec, section 13).
/// </summary>
internal static partial class WrittenContentType
{
    private const string Header
        = "Content-Type";

    public static bool IsText(
        string code)
    {
        if (!MayBeSet()
            .IsMatch(code))
        {
            return false;
        }

        var nodes
            = SyntaxFactory.ParseCompilationUnit(code)
                .DescendantNodes()
                .ToList();

        // `var response = Context.Response;`
        var names
            = nodes
                .OfType<VariableDeclaratorSyntax>()
                .Where(
                    static variable => variable.Initializer is { } value
                        && IsNamed(
                            value.Value,
                            "Response",
                            "Headers"))
                .Select(
                    static variable => variable
                        .Identifier
                        .ValueText)
                .ToHashSet();

        return nodes.Any(
            node => node switch
            {
                AssignmentExpressionSyntax set => IsType(
                    set.Left,
                    names)
                    && SaysText(set.Right),
                InvocationExpressionSyntax
                {
                    Expression: MemberAccessExpressionSyntax
                    {
                        Name.Identifier.ValueText: "Add"
                            or "AddHeader"
                            or "Append"
                            or "AppendHeader"
                            or "Set"
                            or "SetHeader"
                            or "TryAdd",
                    } call,
                    ArgumentList.Arguments: [
                        var name,
                        var value,
                        ..,
                    ],
                } => IsOfResponse(
                    call.Expression,
                    names)
                    && IsHeader(name.Expression)
                    && SaysText(value.Expression),
                _ => false,
            });
    }

    [GeneratedRegex(
        "Content-?Type",
        RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex MayBeSet();

    private static bool IsType(
        ExpressionSyntax target,
        HashSet<string> names)
        => target switch
        {
            MemberAccessExpressionSyntax
            {
                Name.Identifier.ValueText: "ContentType",
            } member => IsOfResponse(
                member.Expression,
                names),
            ElementAccessExpressionSyntax
            {
                ArgumentList.Arguments: [
                    var name,
                ],
            } header => IsOfResponse(
                header.Expression,
                names)
                && IsHeader(name.Expression),
            _ => false,
        };

    private static bool IsOfResponse(
        ExpressionSyntax expression,
        HashSet<string> names)
        => IsNamed(
            expression,
            "Response",
            "Headers")
        || expression is IdentifierNameSyntax name
            && names.Contains(
                name
                    .Identifier
                    .ValueText);

    private static bool IsHeader(
        ExpressionSyntax name)
        => name is LiteralExpressionSyntax
        {
            Token.Value: string text,
        }
        && text.Equals(
            Header,
            StringComparison.OrdinalIgnoreCase)
        || IsNamed(
            name,
            "ContentType");

    // Of two that a condition chooses from, one is enough.
    private static bool SaysText(
        ExpressionSyntax value)
        => value
            .DescendantNodesAndSelf()
            .Any(
                static node => node switch
                {
                    LiteralExpressionSyntax
                    {
                        Token.Value: string text,
                    } => IsTypeOfText(text),
                    InterpolatedStringExpressionSyntax
                    {
                        Contents: [
                            InterpolatedStringTextSyntax first,
                            ..,
                        ],
                    } => IsTypeOfText(
                        first
                            .TextToken
                            .ValueText),
                    // `MediaTypeNames.Text.Plain`.
                    MemberAccessExpressionSyntax
                    {
                        Expression: MemberAccessExpressionSyntax
                        {
                            Expression: var names,
                        },
                    } constant => IsNamed(
                        names,
                        "MediaTypeNames")
                        && !constant
                            .Name
                            .Identifier
                            .ValueText
                            .Contains(
                                "html",
                                StringComparison.OrdinalIgnoreCase),
                    _ => false,
                });

    private static bool IsTypeOfText(
        string text)
        => TypeName()
            .Match(text) is
        {
            Success: true,
        } type
        && !type
            .Value
            .Contains(
                "html",
                StringComparison.OrdinalIgnoreCase);

    [GeneratedRegex(@"^\s*[\w.+*-]+/[\w.+*-]+")]
    private static partial Regex TypeName();

    private static bool IsNamed(
        ExpressionSyntax expression,
        params ReadOnlySpan<string> names)
        => (expression switch
        {
            IdentifierNameSyntax name => name
                .Identifier
                .ValueText,
            MemberAccessExpressionSyntax member => member
                .Name
                .Identifier
                .ValueText,
            PostfixUnaryExpressionSyntax
            {
                Operand: MemberAccessExpressionSyntax member,
            } => member
                .Name
                .Identifier
                .ValueText,
            _ => null,
        }) is { } last
        && names.Contains(last);
}
