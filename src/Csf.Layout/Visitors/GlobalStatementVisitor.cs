using Csf.Domain;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Visitors;

/// <summary>
/// Builds Doc IR for a <see cref="GlobalStatementSyntax"/> — a top-level statement in a
/// <c>Program.cs</c> entry point (a statement at compilation-unit level, with no
/// enclosing type or method). The statement renders at column 0; statement layout is
/// delegated to <see cref="BlockVisitor.BuildTopLevelStatement"/>, the same dispatch a
/// block uses, so every statement kind is already supported. That delegated dispatch
/// already renders the statement's leading and trailing comments, so this visitor must
/// not emit them again — a <see cref="GlobalStatementSyntax"/> and its inner
/// <see cref="StatementSyntax"/> share the same first/last tokens, so re-walking the
/// trivia here would duplicate every comment. The trailing hard line mirrors
/// <see cref="TypeVisitor.Build"/> — each compilation-unit member owns the line break
/// that follows it.
/// </summary>
internal static class GlobalStatementVisitor
{
    public static Doc Build(
        GlobalStatementSyntax globalStatement)
        => new DocConcat(
            [
                BlockVisitor.BuildTopLevelStatement(
                    globalStatement
                        .Statement),
                new DocLine(
                    LineMode.Hard),
            ]);
}
