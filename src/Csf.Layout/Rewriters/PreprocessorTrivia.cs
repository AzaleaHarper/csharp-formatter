using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Rewriters;

// Predicates over preprocessor-directive trivia shared by the member-reorder
// rewriters. A type whose member list carries any directive (`#region`,
// `#if`, etc.) is left in source order so the reorder cannot split a
// directive pair across non-adjacent member slots.
internal static class PreprocessorTrivia
{
    public static bool AnyMemberCarriesDirective(
        SyntaxList<MemberDeclarationSyntax> members)
        => members
            .Any(
                MemberCarriesDirective);

    private static bool MemberCarriesDirective(
        MemberDeclarationSyntax member)
        => member
            .GetLeadingTrivia()
            .Concat(
                member
                    .GetTrailingTrivia())
            .Any(
                trivia =>
                    trivia
                        .HasStructure
                    && trivia.GetStructure() is DirectiveTriviaSyntax);
}
