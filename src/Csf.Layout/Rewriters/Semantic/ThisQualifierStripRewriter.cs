using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Rewriters.Semantic;

/// <summary>
/// Strips a redundant <c>this.</c> member qualifier (spec § 12): <c>this.field</c> becomes
/// <c>field</c> when the bare name still binds to the same member.
/// </summary>
/// <remarks>
/// In <c>C(int x) { this.x = x; }</c> the parameter shadows the field, so stripping the
/// qualifier would turn the assignment into the no-op <c>x = x</c>. The bare name is
/// therefore looked up through the <see cref="SemanticModel"/> at the access's position
/// and the qualifier removed only when that lookup yields the member the qualified access
/// binds to.
/// </remarks>
public sealed class ThisQualifierStripRewriter
    : CSharpSyntaxRewriter
{
    private readonly SemanticModel _model;

    public ThisQualifierStripRewriter(
        SemanticModel model)
    {
        ArgumentNullException
            .ThrowIfNull(
                model);

        _model
            = model;
    }

    public override SyntaxNode? VisitMemberAccessExpression(
        MemberAccessExpressionSyntax node)
    {
        var memberAccessExpressionSyntax
            = (MemberAccessExpressionSyntax)base
                .VisitMemberAccessExpression(
                    node)!;

        if (!IsRedundantThisQualifier(
            node))
        {
            return memberAccessExpressionSyntax;
        }

        return StripQualifier(
            memberAccessExpressionSyntax);
    }

    private bool IsRedundantThisQualifier(
        MemberAccessExpressionSyntax memberAccessExpression)
    {
        if (!IsThisMemberAccess(
            memberAccessExpression))
        {
            return false;
        }

        return BareNameResolvesToSameMember(
            memberAccessExpression);
    }

    private static bool IsThisMemberAccess(
        MemberAccessExpressionSyntax memberAccessExpression)
        => memberAccessExpression
            .IsKind(
                SyntaxKind.SimpleMemberAccessExpression)
            && memberAccessExpression
                .Expression
                .IsKind(
                    SyntaxKind.ThisExpression);

    // LookupSymbols honours C# scoping, so a shadowing parameter or local comes back ahead
    // of the member; restricted to the member's name it yields at most the most-local binding.
    private bool BareNameResolvesToSameMember(
        MemberAccessExpressionSyntax memberAccessExpression)
    {
        var iSymbol
            = _model
                .GetSymbolInfo(
                    memberAccessExpression)
                .Symbol;

        if (iSymbol is null)
        {
            return false;
        }

        var memberName
            = memberAccessExpression
                .Name
                .Identifier
                .ValueText;

        var bareNameSymbols
            = _model
                .LookupSymbols(
                    memberAccessExpression
                        .SpanStart,
                    name: memberName);

        if (bareNameSymbols.Length != 1)
        {
            return false;
        }

        return SymbolEqualityComparer
            .Default
            .Equals(
                iSymbol,
                bareNameSymbols[0]);
    }

    private static SimpleNameSyntax StripQualifier(
        MemberAccessExpressionSyntax memberAccessExpression)
        => memberAccessExpression
            .Name
            .WithLeadingTrivia(
                memberAccessExpression
                    .GetLeadingTrivia())
            .WithTrailingTrivia(
                memberAccessExpression
                    .GetTrailingTrivia());
}
