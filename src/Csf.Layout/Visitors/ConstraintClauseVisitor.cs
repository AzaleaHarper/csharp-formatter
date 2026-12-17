using Csf.Domain;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Visitors;

/// <summary>
/// Builds the Doc IR for <c>where T : ...</c> constraint clauses, each on its own line one
/// level in from the header (spec § 3), in the order written.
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
            docList
                .Add(
                    DocLine.Hard);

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

    // Only a clause with exactly one type constraint lets that type's generic list chop
    // (spec § 3): with several, the list that ran the line long would chop mid-clause
    // (`IEquatable<` / `    TValue>, IConvertible`) where a break between constraints is
    // the natural one, a shape not chosen yet. A clause holding a comment stays as written.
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
                                typeConstraint
                                    .Type)
                        : NormalizedText
                            .SafeNormalizedDoc(
                                clause
                                    .Constraints[index]));
        }

        return new DocConcat(
            items);
    }
}
