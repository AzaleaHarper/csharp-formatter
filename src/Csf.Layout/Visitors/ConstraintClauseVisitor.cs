using Csf.Domain;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Visitors;

/// <summary>
/// Builds Doc IR for `where T : ...` constraint clauses on generic methods and types.
/// Plan 2: each clause on its own line, indented +1 from the declaration header.
/// Renders each clause via NormalizeWhitespace, but for a generic list in a type
/// constraint, which fits or chops (spec § 4.3, 2026-12-12); full rewrite handling
/// (canonical clause ordering) is Task 20 / Plan 3.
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

        List<Doc> docList
            = new(
                clauses.Count * 4);

        foreach (var clause in clauses)
        {
            // TODO(Task 20): Plan 2 preserves constraint clauses as written via
            // NormalizeWhitespace; Plan 3 may alphabetize or otherwise rewrite.
            docList
                .Add(
                    new DocLine(
                        LineMode.Hard));

            // Comments stay where they were: own-line comments above a clause (its leading
            // trivia) go on their own lines above it, a `// note` after it (its trailing
            // trivia) ends its line, and a line comment inside it keeps the next line at
            // the clause's indent.
            docList
                .Add(
                    CommentVisitor
                        .BuildLeading(
                            clause));

            docList
                .Add(
                    ClauseDoc(
                        clause));

            docList
                .Add(
                    CommentVisitor
                        .BuildTrailing(
                            clause));
        }

        return new DocIndent(
            1,
            new DocConcat(
                docList));
    }

    // A clause renders as written, normalized, unless its one type constraint holds a
    // generic list that can chop: then that type renders through the central type builder,
    // its list fitting or chopping (spec § 4.3), as a base list's types do
    // (`where T : IStore<` / `    TKey,` / `    TValue>`), the clause's other constraints
    // (`class`, `new()`) staying on its line. A clause with several type constraints keeps
    // the old path: the list that ran the line long would chop, however short, mid-clause
    // (`IEquatable<` / `    TValue>, IConvertible`), where a break between constraints
    // is the natural one, a shape not chosen yet. So does a clause holding a comment.
    private static Doc ClauseDoc(
        TypeParameterConstraintClauseSyntax clause)
    {
        var typeConstraints
            = clause
                .Constraints
                .OfType<TypeConstraintSyntax>()
                .ToList();

        if (typeConstraints.Count != 1
            || !CommentVisitor
                .HasNothingButWhitespaceInside(
                    clause)
            || !typeConstraints[0]
                .Type
                .DescendantNodesAndSelf()
                .OfType<TypeArgumentListSyntax>()
                .Any(
                    TypeArgumentListDoc.CanChop))
        {
            return NormalizedText
                .SafeNormalizedDoc(
                    clause);
        }

        List<Doc> items =
        [
            new DocText(
                $"where {clause.Name.Identifier.Text} : "),
        ];

        for (
            var index = 0;
            index < clause.Constraints.Count;
            index++)
        {
            if (index > 0)
            {
                items
                    .Add(
                        new DocText(
                            ", "));
            }

            items
                .Add(
                    clause
                        .Constraints[index] is TypeConstraintSyntax typeConstraint
                        ? TypeReferenceVisitor
                            .Build(
                                typeConstraint.Type)
                        : NormalizedText
                            .SafeNormalizedDoc(
                                clause
                                    .Constraints[index]));
        }

        return new DocConcat(
            items);
    }
}
