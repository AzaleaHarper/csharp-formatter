using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Rewriters;

/// <summary>
/// Moves each local function to just before the statement that first uses it, the unused
/// ones to the end of the block alphabetically (spec § 7, step 4). The whole call graph
/// lives in one block, so first-use order needs no semantic model.
/// </summary>
public sealed class LocalFunctionPlacementRewriter
    : CSharpSyntaxRewriter
{
    public override SyntaxNode? VisitBlock(
        BlockSyntax node)
    {
        node
            = (BlockSyntax)base
                .VisitBlock(
                    node)!;

        return node
            .WithStatements(
                PlaceLocalFunctions(
                    node.Statements));
    }

    private static SyntaxList<StatementSyntax> PlaceLocalFunctions(
        SyntaxList<StatementSyntax> statements)
    {
        List<LocalFunctionStatementSyntax> localFunctions
            =
            [
                ..statements.OfType<LocalFunctionStatementSyntax>(),
            ];

        if (localFunctions.Count == 0)
        {
            return statements;
        }

        List<StatementSyntax> otherStatements
            =
            [
                ..statements
                    .Where(
                        statement => statement is not LocalFunctionStatementSyntax),
            ];

        HashSet<string> names
            =
            [
                ..localFunctions
                    .Select(
                        localFunction => localFunction
                            .Identifier
                            .ValueText),
            ];

        var byName
            = localFunctions
                .ToDictionary(
                    localFunction => localFunction
                        .Identifier
                        .ValueText,
                    StringComparer.Ordinal);

        var slot
            = ComputeSlots(
                names,
                localFunctions,
                otherStatements);

        List<StatementSyntax> result
            = new(
                statements.Count);

        for (
            int index = 0;
            index <= otherStatements.Count;
            index++)
        {
            var anchorSlot
                = index < otherStatements.Count
                ? index
                : int.MaxValue;

            foreach (string name in GroupAt(
                anchorSlot,
                byName,
                names,
                slot))
            {
                result
                    .Add(
                        byName[name]);
            }

            if (index < otherStatements.Count)
            {
                result
                    .Add(
                        otherStatements[index]);
            }
        }

        return SyntaxFactory.List(
            result);
    }

    private static Dictionary<string, int> ComputeSlots(
        HashSet<string> localFunctionNames,
        List<LocalFunctionStatementSyntax> localFunctions,
        List<StatementSyntax> otherStatements)
    {
        var slot
            = localFunctions
                .ToDictionary(
                    localFunction => localFunction
                        .Identifier
                        .ValueText,
                    localFunction => FirstUseSlot(
                        localFunction
                            .Identifier
                            .ValueText,
                        otherStatements),
                    StringComparer.Ordinal);

        // A callee must appear no later than its caller's first use, so the caller's
        // earlier slot propagates down the call graph until nothing changes.
        for (
            bool changed = true;
            changed;
            )
        {
            changed
                = false;

            foreach (LocalFunctionStatementSyntax caller in localFunctions)
            {
                var callerSlot
                    = slot[
                        caller
                            .Identifier
                            .ValueText];

                foreach (string callee in CalleesOf(
                    caller,
                    localFunctionNames))
                {
                    if (slot[callee] <= callerSlot)
                    {
                        continue;
                    }

                    slot[callee]
                        = callerSlot;

                    changed
                        = true;
                }
            }
        }

        return slot;
    }

    private static int FirstUseSlot(
        string name,
        List<StatementSyntax> otherStatements)
    {
        for (
            int index = 0;
            index < otherStatements.Count;
            index++)
        {
            if (References(
                name,
                otherStatements[index]))
            {
                return index;
            }
        }

        return int.MaxValue;
    }

    private static bool References(
        string name,
        StatementSyntax statement)
        => statement
            .DescendantNodesAndSelf()
            .OfType<IdentifierNameSyntax>()
            .Any(
                identifier => identifier
                    .Identifier
                    .ValueText
                    == name);

    private static List<string> GroupAt(
        int anchorSlot,
        Dictionary<string, LocalFunctionStatementSyntax> byName,
        HashSet<string> localFunctionNames,
        Dictionary<string, int> slot)
    {
        List<string> group
            =
            [
                ..slot
                    .Where(
                        entry => entry.Value == anchorSlot)
                    .Select(
                        entry => entry.Key)
                    .OrderBy(
                        name => name,
                        StringComparer.Ordinal),
            ];

        // Emit a callee before its caller; alphabetical otherwise and for cycles.
        List<string> ordered
            = new(
                group.Count);

        HashSet<string> remaining
            = new(
                group,
                StringComparer.Ordinal);

        while (remaining.Count > 0)
        {
            var next
                = group
                    .FirstOrDefault(
                        name => remaining
                            .Contains(
                                name)
                            && !CalleesOf(
                                byName[name],
                                localFunctionNames)
                                .Any(
                                    callee => callee != name
                                        && remaining
                                            .Contains(
                                                callee)))
                ?? group
                    .First(
                        remaining.Contains);

            ordered
                .Add(
                    next);

            remaining
                .Remove(
                    next);
        }

        return ordered;
    }

    private static IEnumerable<string> CalleesOf(
        LocalFunctionStatementSyntax localFunction,
        HashSet<string> localFunctionNames)
        => ReferencedNames(
            localFunctionNames,
            localFunction)
            .Where(
                name => name
                    != localFunction
                        .Identifier
                        .ValueText);

    private static IEnumerable<string> ReferencedNames(
        HashSet<string> candidates,
        SyntaxNode scope)
        => scope
            .DescendantNodes()
            .OfType<IdentifierNameSyntax>()
            .Select(
                identifier => identifier
                    .Identifier
                    .ValueText)
            .Where(
                candidates.Contains)
            .Distinct();
}
