using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Visitors;

/// <summary>
/// The single unified wrapping predicate (Plan 4 / Task 24h). An expression wraps onto
/// multiple lines iff it is a "chain of 2+ links"; anything with one link or fewer stays
/// inline. Every visitor that owns a layout decision — the <c>=</c> clause, the
/// <c>=&gt;</c> expression body, a <c>return</c>, a switch-expression arm — asks
/// <see cref="Wraps"/> the one question, so the whole formatter agrees on what a "wrapping"
/// expression is.
/// </summary>
/// <remarks>
/// The rule, by expression kind:
/// <list type="bullet">
/// <item><b>Member-access / invocation chain</b> — wraps iff it has 2 or more <c>.</c>-links.
///   <c>a.B().C()</c> wraps; <c>a.B()</c>, <c>a.B</c>, <c>obj.Method()</c>,
///   <c>new Inner().Value</c> (one <c>.</c>-link) stay inline.</item>
/// <item><b>Binary expression</b> — wraps iff it has 2 or more operators. <c>a + b + c</c>
///   wraps; a single-operator binary (<c>a + b</c>, <c>x * 2</c>) stays inline.</item>
/// <item><b>Conditional <c>?:</c></b> — always wraps (chops to three lines).</item>
/// <item><b>Switch expression</b> — always wraps (every arm on its own line).</item>
/// <item><b>Lambda</b> — wraps iff its body is a block or a wrapping expression by the rules
///   above. A lambda whose body is a single access, a 1-call chain, a single-operator
///   binary, or another lambda stays fully inline.</item>
/// <item>Every other kind stays inline.</item>
/// </list>
/// A <c>?.</c>-chain shapes as a <see cref="ConditionalAccessExpressionSyntax"/> whose
/// inline rendering Plan 4 keeps; it does not wrap here.
/// </remarks>
internal static class ExpressionWrapping
{
    /// <summary>
    /// True when <paramref name="expression"/> renders on more than one line under the
    /// unified wrapping rule.
    /// </summary>
    public static bool Wraps(ExpressionSyntax expression) => expression switch
    {
        BinaryExpressionSyntax binary => CountBinaryOperators(binary) >= 2,
        ConditionalExpressionSyntax => true,
        InvocationExpressionSyntax invocation => CountChainLinks(invocation) >= 2,
        LambdaExpressionSyntax lambda => LambdaBodyWraps(lambda),
        MemberAccessExpressionSyntax memberAccess => CountChainLinks(memberAccess) >= 2,
        SwitchExpressionSyntax => true,
        _ => false,
    };

    /// <summary>
    /// True when <paramref name="lambda"/>'s body forces the lambda onto multiple lines —
    /// a block body, or an expression body that itself wraps. A 1-call-chain /
    /// single-access / single-operator-binary / nested-lambda body keeps the lambda inline.
    /// </summary>
    private static bool LambdaBodyWraps(LambdaExpressionSyntax lambda) => lambda.Body switch
    {
        BlockSyntax => true,
        ExpressionSyntax expression => Wraps(expression),
        _ => false,
    };

    /// <summary>
    /// Counts the binary operators anywhere in <paramref name="expression"/>'s tree. A
    /// single-operator binary (<c>a + b</c>) returns 1; <c>a + b + c</c> and
    /// <c>a + b - c</c> both return 2.
    /// </summary>
    private static int CountBinaryOperators(ExpressionSyntax expression)
    {
        if (expression is not BinaryExpressionSyntax binary)
        {
            return 0;
        }
        return 1 + CountBinaryOperators(binary.Left) + CountBinaryOperators(binary.Right);
    }

    /// <summary>
    /// Counts the <c>.</c>-links in a member-access / invocation chain. <c>a.B</c> and
    /// <c>a.B()</c> have one link; <c>a.B().C()</c> has two. An invocation's argument
    /// list adds no link of its own — only the dotted member-access does. The dots inside
    /// a <c>new Qualified.Type()</c> receiver count too (Plan 4 Task 24f gap 4): the
    /// chain-chop renderer breaks them, so the wrapping predicate must agree.
    /// </summary>
    private static int CountChainLinks(ExpressionSyntax expression) => expression switch
    {
        InvocationExpressionSyntax invocation => CountChainLinks(invocation.Expression),
        MemberAccessExpressionSyntax memberAccess => 1 + CountChainLinks(memberAccess.Expression),
        ObjectCreationExpressionSyntax { Type: QualifiedNameSyntax qualifiedName }
            => CountQualifiedNameDots(qualifiedName),
        _ => 0,
    };

    /// <summary>
    /// Counts the dots in a qualified type name — <c>A.B</c> has one, <c>A.B.C</c> two.
    /// </summary>
    private static int CountQualifiedNameDots(NameSyntax name) => name switch
    {
        QualifiedNameSyntax qualifiedName => 1 + CountQualifiedNameDots(qualifiedName.Left),
        _ => 0,
    };
}
