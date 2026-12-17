using Csf.Domain;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Visitors;

/// <summary>
/// Builds the Doc IR for a top-level statement, at column 0, through the dispatch a
/// block uses.
/// </summary>
/// <remarks>
/// A <see cref="GlobalStatementSyntax"/> shares its first and last tokens with its inner
/// statement, whose comments <see cref="BlockVisitor.BuildTopLevelStatement"/> already
/// renders; emitting them here too would duplicate every one. Each compilation-unit
/// member owns the line break after it, as in <see cref="TypeVisitor.Build"/>.
/// </remarks>
internal static class GlobalStatementVisitor
{
    public static Doc Build(
        GlobalStatementSyntax globalStatement)
        => new DocConcat(
            [
                BlockVisitor
                    .BuildTopLevelStatement(
                        globalStatement
                            .Statement),
                DocLine.Hard,
            ]);
}
