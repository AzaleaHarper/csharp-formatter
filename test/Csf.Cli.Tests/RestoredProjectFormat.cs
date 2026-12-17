using Csf.Workspace;
using Xunit;

namespace Csf.Cli.Tests;

/// <summary>
/// Formats one file inside a project csf loads as a workspace, as the CLI does for a file of a
/// restored project; the tests of what only a loaded project can tell share it.
/// </summary>
internal static class RestoredProjectFormat
{
    /// <summary>
    /// The formatted text of <see cref="FormatResultAsync"/>'s file, which csf must not have refused.
    /// </summary>
    public static async Task<string> FormatAsync(
        string projectXml,
        string source,
        IReadOnlyList<string> targets,
        string? otherSource = null)
    {
        var formatResult
            = await FormatResultAsync(
                projectXml,
                source,
                targets,
                otherSource);

        Assert.True(
            formatResult.Status != FormatStatus.Errored,
            formatResult.ErrorMessage);

        Assert.NotNull(
            formatResult.FormattedText);

        return formatResult.FormattedText;
    }

    /// <summary>
    /// Writes a restored project (a project.assets.json newer than the project file, one target per
    /// framework), loads it as the CLI does, publishes the workspace and formats Holder.cs, the
    /// file of <paramref name="source"/>; <paramref name="otherSource"/>, when given, is a second
    /// file of the project, Other.cs.
    /// </summary>
    public static async Task<FormatResult> FormatResultAsync(
        string projectXml,
        string source,
        IReadOnlyList<string> targets,
        string? otherSource = null)
    {
        SemanticModelProvider.SetActiveWorkspace(
            workspace: null);

        var directoryInfo
            = Directory.CreateTempSubdirectory(
                prefix: "csf-project-");

        try
        {
            var projectPath
                = Path.Combine(
                    directoryInfo.FullName,
                    "App.csproj");

            File.WriteAllText(
                projectPath,
                projectXml);

            var objDirectory
                = Directory.CreateDirectory(
                    Path.Combine(
                        directoryInfo.FullName,
                        "obj"));

            var assetsPath
                = Path.Combine(
                    objDirectory.FullName,
                    "project.assets.json");

            File.WriteAllText(
                assetsPath,
                $$"""{ "targets": { {{string.Join(", ", targets.Select(target => $"\"{target}\": {{}}"))}} }, "libraries": {}, "packageFolders": {} }""");

            File.SetLastWriteTimeUtc(
                assetsPath,
                File.GetLastWriteTimeUtc(
                    projectPath)
                    .AddMinutes(
                        1));

            var path
                = Path.Combine(
                    directoryInfo.FullName,
                    "Holder.cs");

            File.WriteAllText(
                path,
                source);

            if (otherSource is not null)
            {
                File.WriteAllText(
                    Path.Combine(
                        directoryInfo.FullName,
                        "Other.cs"),
                    otherSource);
            }

            var prePassResult
                = await ParameterReorderPrePass.RunAsync(
                    [
                        path,
                    ],
                    memberReorderEnabled: true,
                    parameterReorderEnabled: true);

            SemanticModelProvider.SetActiveWorkspace(
                isFullySound: prePassResult.WorkspaceModel?.IsFullySound
                    ?? false,
                workspace: prePassResult.WorkspaceModel);

            return await new FormatRunner(
                resolver: CsfConfigResolver.ForScope(
                    [
                        path,
                    ]))
                .FormatAsync(
                    captureText: true,
                    checkOnly: false,
                    path: path,
                    useWorkspace: true);
        }
        finally
        {
            SemanticModelProvider.SetActiveWorkspace(
                workspace: null);

            foreach (var file in directoryInfo
                .EnumerateFiles(
                    "*",
                    SearchOption.AllDirectories))
            {
                file.Attributes
                    = FileAttributes.Normal;
            }

            directoryInfo
                .Delete(
                    recursive: true);
        }
    }
}
