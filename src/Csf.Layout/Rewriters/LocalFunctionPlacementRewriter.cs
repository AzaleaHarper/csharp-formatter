using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Rewriters;

/// <summary>
/// Moves each local function to just before the statement that first uses it, the unused
/// ones to the end of the block alphabetically (spec § 7, step 4). The whole call graph
/// lives in one block, so first-use order needs no semantic model.
/// </summary>
/// <remarks>
/// A local function may stand before a variable it mentions only as an error (CS0841), so one
/// whose place would be above such a variable, its own or one of a local function it calls,
/// stays where it was: a <c>const</c>, and a variable the function only assigns, may be
/// declared after the statement that first calls it.
/// </remarks>
public sealed class LocalFunctionPlacementRewriter
    : CommentKeepingRewriter
{
    public override SyntaxNode? VisitBlock(
        BlockSyntax node)
    {
        node
            = (BlockSyntax)base.VisitBlock(node)!;

        return node.WithStatements(
            PlaceLocalFunctions(node));
    }

    private static SyntaxList<StatementSyntax> PlaceLocalFunctions(
        BlockSyntax block)
    {
        var statements
            = block.Statements;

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
                ..statements.Where(
                    statement => statement is not LocalFunctionStatementSyntax),
            ];

        HashSet<string> names
            =
            [
                ..localFunctions.Select(
                    localFunction => localFunction
                        .Identifier
                        .ValueText),
            ];

        var byName
            = localFunctions.ToDictionary(
                localFunction => localFunction
                    .Identifier
                    .ValueText,
                StringComparer.Ordinal);

        var slot
            = ComputeSlots(
                [],
                names,
                localFunctions,
                otherStatements);

        var kept
            = KeptWhereTheyStand(
                block,
                names,
                localFunctions,
                otherStatements,
                slot);

        // What a kept function calls follows it, not the place it would have had.
        if (kept.Count > 0)
        {
            slot
                = ComputeSlots(
                    kept,
                    names,
                    localFunctions,
                    otherStatements);
        }

        List<StatementSyntax> result
            = new(statements.Count);

        for (int index = 0;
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
                result.Add(byName[name]);
            }

            if (index < otherStatements.Count)
            {
                result.Add(otherStatements[index]);
            }
        }

        return SyntaxFactory.List(result);
    }

    // `kept`: the functions that stay in the slot given there.
    private static Dictionary<string, int> ComputeSlots(
        Dictionary<string, int> kept,
        HashSet<string> localFunctionNames,
        List<LocalFunctionStatementSyntax> localFunctions,
        List<StatementSyntax> otherStatements)
    {
        var slot
            = localFunctions.ToDictionary(
                localFunction => localFunction
                    .Identifier
                    .ValueText,
                localFunction => kept.TryGetValue(
                    localFunction
                        .Identifier
                        .ValueText,
                    out var keptSlot)
                    ? keptSlot
                    : FirstUseSlot(
                        localFunction
                            .Identifier
                            .ValueText,
                        otherStatements),
                StringComparer.Ordinal);

        // A callee must appear no later than its caller's first use, so the caller's
        // earlier slot propagates down the call graph until nothing changes.
        for (bool changed = true;
             changed;)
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
                    if (slot[callee] <= callerSlot
                        || kept.ContainsKey(callee))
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
        for (int index = 0;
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
        => ReferencedNames(
            new HashSet<string>(StringComparer.Ordinal)
            {
                name,
            },
            statement)
            .Any();

    // The functions whose slot is above a variable they mention, straight or through a
    // function they call, each with the slot it stands in now.
    private static Dictionary<string, int> KeptWhereTheyStand(
        BlockSyntax block,
        HashSet<string> localFunctionNames,
        List<LocalFunctionStatementSyntax> localFunctions,
        List<StatementSyntax> otherStatements,
        Dictionary<string, int> slot)
    {
        Dictionary<string, int> firstSlotBelow
            = new(StringComparer.Ordinal);

        for (var index = 0;
             index < otherStatements.Count;
             index++)
        {
            foreach (var variable in BlockScopeNames.VariablesDeclaredBy(
                block,
                otherStatements[index]))
            {
                firstSlotBelow[variable]
                    = index + 1;
            }
        }

        HashSet<string> variables
            = new(
                firstSlotBelow.Keys,
                StringComparer.Ordinal);

        var highestSlot
            = localFunctions.ToDictionary(
                localFunction => localFunction
                    .Identifier
                    .ValueText,
                localFunction => BlockScopeNames.MentionsOf(
                    variables,
                    localFunction)
                    .Select(
                        mention => firstSlotBelow[
                            mention
                                .Identifier
                                .ValueText])
                    .DefaultIfEmpty(0)
                    .Max(),
                StringComparer.Ordinal);

        for (var changed = true;
             changed;)
        {
            changed
                = false;

            foreach (var caller in localFunctions)
            {
                var name
                    = caller
                        .Identifier
                        .ValueText;

                foreach (var callee in CalleesOf(
                    caller,
                    localFunctionNames))
                {
                    if (highestSlot[callee] <= highestSlot[name])
                    {
                        continue;
                    }

                    highestSlot[name]
                        = highestSlot[callee];

                    changed
                        = true;
                }
            }
        }

        return localFunctions
            .Select(
                localFunction => localFunction
                    .Identifier
                    .ValueText)
            .Where(
                name => slot[name] < highestSlot[name])
            .ToDictionary(
                name => name,
                name => SlotOf(
                    name,
                    block.Statements,
                    otherStatements.Count),
                StringComparer.Ordinal);
    }

    // The slot a local function stands in: before how many other statements it comes.
    private static int SlotOf(
        string name,
        SyntaxList<StatementSyntax> statements,
        int otherStatementCount)
    {
        var index
            = statements
                .TakeWhile(
                    statement => statement is not LocalFunctionStatementSyntax localFunction
                        || localFunction
                            .Identifier
                            .ValueText
                            != name)
                .Count(
                    statement => statement is not LocalFunctionStatementSyntax);

        return index == otherStatementCount
            ? int.MaxValue
            : index;
    }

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
                    .Select(entry => entry.Key)
                    .OrderBy(
                        name => name,
                        StringComparer.Ordinal),
            ];

        // Emit a callee before its caller; alphabetical otherwise and for cycles.
        List<string> ordered
            = new(group.Count);

        HashSet<string> remaining
            = new(
                group,
                StringComparer.Ordinal);

        while (remaining.Count > 0)
        {
            var next
                = group.FirstOrDefault(
                    name => remaining.Contains(name)
                        && !CalleesOf(
                            byName[name],
                            localFunctionNames)
                            .Any(
                                callee => callee != name
                                    && remaining.Contains(callee)))
                ?? group.First(remaining.Contains);

            ordered.Add(next);

            remaining.Remove(next);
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

    // The local functions a statement of their block uses. A type of the same name is none.
    private static IEnumerable<string> ReferencedNames(
        HashSet<string> candidates,
        StatementSyntax scope)
        => BlockScopeNames.MentionsOf(
            candidates,
            scope)
            .Where(
                mention => !SyntaxFacts.IsInTypeOnlyContext(mention))
            .Select(
                mention => mention
                    .Identifier
                    .ValueText)
            .Distinct();
}
