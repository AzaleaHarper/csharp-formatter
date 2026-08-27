using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Rewriters.Semantic;

/// <summary>
/// Strips a redundant <c>this.</c> member qualifier — <c>this.field</c> becomes
/// <c>field</c> (spec § 4.12). The qualifier is dropped only when the bare name still
/// binds to the <em>same</em> member symbol; it is kept when a parameter or local of
/// the same name shadows the member.
/// </summary>
/// <remarks>
/// <para>
/// CORRECTNESS GUARD: in a constructor <c>C(int x) { this.x = x; }</c> the parameter
/// <c>x</c> shadows the field <c>x</c>, so stripping <c>this.</c> would turn the
/// assignment into the no-op <c>x = x</c>. This rewriter consults the
/// <see cref="SemanticModel"/>: it resolves the member-access symbol, then asks
/// <see cref="SemanticModel.LookupSymbols(int, INamespaceOrTypeSymbol, string, bool)"/>
/// which symbol the bare name binds to at that source position. <c>LookupSymbols</c>
/// honours C# scoping — a shadowing parameter or local is returned ahead of the
/// member — so the qualifier is removed only when the looked-up symbol is the same
/// member the qualified access binds to.
/// </para>
/// <para>
/// SCOPE: only the <c>this.member</c> member-access form is in scope. Bare <c>this</c>
/// passed as an argument, the <c>this[...]</c> indexer-access form, and an
/// extension-method invocation pattern are all left untouched — the visitor only
/// rewrites a <see cref="MemberAccessExpressionSyntax"/> whose expression is a
/// <see cref="ThisExpressionSyntax"/>. When in doubt the qualifier is kept.
/// </para>
/// </remarks>
public sealed class ThisQualifierStripRewriter
    : CSharpSyntaxRewriter
{
    private readonly SemanticModel _model;

    public ThisQualifierStripRewriter(
        SemanticModel model)
    {
        ArgumentNullException.ThrowIfNull(
            model);

        _model
            = model;
    }

    /// <summary>
    /// Reports whether the bare member name, looked up at the qualifier's source
    /// position, resolves to the exact symbol the <c>this.</c>-qualified access binds
    /// to. A shadowing parameter or local makes the bare name bind elsewhere, so the
    /// qualifier is then required. The lookup is restricted to the member's name, so
    /// at most one symbol — the most-local binding — comes back.
    /// </summary>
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
}
