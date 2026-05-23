using Csf.Domain;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Visitors;

/// <summary>
/// Builds Doc IR for `where T : ...` constraint clauses on generic methods and types.
/// Plan 2: each clause on its own line, indented +1 from the declaration header.
/// Renders each clause via NormalizeWhitespace as a placeholder; full rewrite handling
/// (canonical clause ordering, multi-line splits) is Task 20 / Plan 3.
/// </summary>
internal static class ConstraintClauseVisitor
{
    public static Doc Build(
        SyntaxList<TypeParameterConstraintClauseSyntax> clauses)
    {
        if (clauses.Count == 0)
        {
            return DocEmpty.Instance;
        }

        var docList
            = new List<Doc>(
                clauses.Count * 2);

        foreach (var clause in clauses)
        {
            // TODO(Task 20): Plan 2 preserves constraint clauses as written via
            // NormalizeWhitespace; Plan 3 may alphabetize or otherwise rewrite.
            docList
                .Add(
                    new DocLine(
                        LineMode.Hard));

            docList
                .Add(
                    new DocText(
                        clause
                            .WithoutTrivia()
                            .NormalizeWhitespace()
                            .ToFullString()
                            .Trim()));
        }

        return new DocIndent(
            1,
            new DocConcat(
                docList));
    }
}
