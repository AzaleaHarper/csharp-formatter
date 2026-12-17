using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Rewriters;

/// <summary>
/// Directive predicates for the member-reorder rewriters: a type whose members carry any
/// directive stays in source order, or the reorder could split a directive pair.
/// </summary>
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
                trivia => trivia.HasStructure
                    && trivia
                        .GetStructure() is DirectiveTriviaSyntax);
}
