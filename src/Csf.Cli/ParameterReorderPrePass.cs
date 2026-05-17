using Csf.Io;
using Csf.Workspace;

namespace Csf.Cli;

/// <summary>
/// CLI bridge for the whole-set pre-passes. Reads every target file's text, then runs
/// the whole-set passes that must see the entire file set at once — the parameter
/// reorder (<see cref="WholeSetParameterReorder"/>) followed by the member reorder
/// (<see cref="WholeSetMemberReorder"/>) — and returns the rewritten text for the files
/// any pre-pass actually changed.
/// </summary>
/// <remarks>
/// <para>
/// The member reorder runs <em>after</em> the parameter reorder so it operates on the
/// already-parameter-reordered text and its whole-set family resolution sees the final
/// signatures.
/// </para>
/// <para>
/// The returned text is fed to <see cref="FormatRunner"/> per file; the pre-pass never
/// writes to disk itself, so <c>--check</c> stays correct — a file the pre-pass would
/// alter still surfaces because <see cref="FormatRunner"/> compares the final formatted
/// output to the original on-disk text.
/// </para>
/// </remarks>
internal static class ParameterReorderPrePass
{
    public static async Task<IReadOnlyDictionary<string, string>> RunAsync(
        IReadOnlyList<string> files)
    {
        var originalText = new Dictionary<string, string>(
            files
                .Count);

        var paramInputs = new List<WholeSetParameterReorder.FileText>(
            files
                .Count);

        foreach (string file in files)
        {
            var sourceFile = await SourceFileReader.ReadAsync(
                file);

            originalText[file]
                = sourceFile
                    .Text;

            paramInputs
                .Add(
                    new WholeSetParameterReorder.FileText(
                    file,
                    sourceFile
                        .Text));
        }

        IReadOnlyList<WholeSetParameterReorder.FileText> afterParams = WholeSetParameterReorder.Run(
            paramInputs);

        var memberInputs
            = afterParams
                .Select(file => new WholeSetMemberReorder.FileText(file.Path, file.Source))
                .ToList();

        IReadOnlyList<WholeSetMemberReorder.FileText> afterMembers = WholeSetMemberReorder.Run(
            memberInputs);

        // A file is "changed" by the pre-pass when its final text differs from the
        // original on-disk text, regardless of which of the two passes touched it.
        var changed = new Dictionary<string, string>();

        foreach (WholeSetMemberReorder.FileText fileText in afterMembers)
        {
            if (fileText.Source != originalText[fileText.Path])
            {
                changed[fileText.Path]
                    = fileText
                        .Source;
            }
        }

        return changed;
    }
}
