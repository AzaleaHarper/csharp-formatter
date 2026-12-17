using Csf.Domain;

namespace Csf.Layout.Visitors;

/// <summary>
/// Builds the Doc IR for a top-level statement member, at column 0, from the statement's
/// own layout (<see cref="BlockVisitor.BuildTopLevelStatement"/>).
/// </summary>
/// <remarks>
/// A <see cref="GlobalStatementSyntax"/> shares its first and last tokens with its inner
/// statement, whose comments the statement's layout already renders; emitting them here
/// too would duplicate every one. Each compilation-unit member owns the line break after
/// it, as in <see cref="TypeVisitor.Build"/>.
/// </remarks>
internal static class GlobalStatementVisitor
{
    public static Doc Build(
        Doc statement)
        => new DocConcat(
            [
                statement,
                DocLine.Hard,
            ]);
}
