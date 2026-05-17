using Csf.Io;
using Csf.Workspace;

namespace Csf.Cli;

/// <summary>
/// CLI bridge for the whole-set parameter-reorder pre-pass. Reads every target file's
/// text, runs <see cref="WholeSetParameterReorder"/> over the whole set, and returns
/// the rewritten text for the files the pre-pass actually changed.
/// </summary>
/// <remarks>
/// The returned text is fed to <see cref="FormatRunner"/> per file; the pre-pass never
/// writes to disk itself, so <c>--check</c> stays correct — a file the pre-pass would
/// alter still surfaces because <see cref="FormatRunner"/> compares the final formatted
/// output to the original on-disk text.
/// </remarks>
internal static class ParameterReorderPrePass
{
    public static async Task<IReadOnlyDictionary<string, string>> RunAsync(
        IReadOnlyList<string> files)
    {
        var inputs = new List<WholeSetParameterReorder.FileText>(files.Count);
        foreach (string file in files)
        {
            SourceFile sourceFile = await SourceFileReader.ReadAsync(file);
            inputs.Add(new WholeSetParameterReorder.FileText(file, sourceFile.Text));
        }

        IReadOnlyList<WholeSetParameterReorder.FileText> rewritten =
            WholeSetParameterReorder.Run(inputs);

        var changed = new Dictionary<string, string>();
        foreach (WholeSetParameterReorder.FileText fileText in rewritten)
        {
            if (fileText.Changed)
            {
                changed[fileText.Path] = fileText.Source;
            }
        }
        return changed;
    }
}
