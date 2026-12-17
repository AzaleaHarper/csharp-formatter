using Csf.Workspace.Loading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace Csf.Workspace.Tests.Loading;

/// <summary>
/// Test-only factory for <see cref="ProjectCompilation"/>: <see cref="ProjectLoader"/> carries the
/// full <see cref="ProjectFile"/> parsed from disk, which tests rarely need, so this fills those
/// fields with empty values.
/// </summary>
internal static class ProjectCompilationFactory
{
    public static ProjectCompilation Of(
        CSharpCompilation compilation,
        string projectFilePath,
        TargetFramework targetFramework,
        bool referencesAreApproximate = false)
        => new(
            compilation,
            new ProjectFile(
                CompileFiles: [],
                ConditionalDefineConstants: [],
                DefineConstants: [],
                ImplicitUsingsEnabled: false,
                InternalsVisibleToAssemblies: [],
                LangVersions: new Dictionary<TargetFramework, string>(),
                NullableContextOptions: NullableContextOptions.Disable,
                ProjectFilePath: projectFilePath,
                ProjectReferences: [],
                TargetFrameworks: [
                    targetFramework,
                ]),
            targetFramework)
        {
            ReferencesAreApproximate = referencesAreApproximate,
        };
}
