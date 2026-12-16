namespace Csf.Workspace.Loading;

/// <summary>
/// The MSBuild property names the loader reads from project files and from MSBuild's
/// evaluation output.
/// </summary>
internal static class MsBuildProperty
{
    public const string DefineConstants
        = "DefineConstants";

    public const string LangVersion
        = "LangVersion";

    public const string TargetFramework
        = "TargetFramework";

    public const string TargetFrameworks
        = "TargetFrameworks";
}
