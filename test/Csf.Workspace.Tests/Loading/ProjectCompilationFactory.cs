using Csf.Workspace.Loading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace Csf.Workspace.Tests.Loading;

/// <summary>
/// Test-only factory for <see cref="ProjectCompilation"/>. Production code
/// always constructs <see cref="ProjectCompilation"/> through
/// <see cref="ProjectLoader"/>, which carries the full <see cref="ProjectFile"/>
/// parsed from disk; tests rarely need any project-file content, so this helper
/// fills the irrelevant fields with empty values.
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
