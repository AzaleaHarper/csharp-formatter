using Csf.Workspace.Loading;
using Xunit;

namespace Csf.Workspace.Tests.Loading;

public sealed class FrameworkReferencesTests
{
    [Fact]
    public void RefAssemblies_Falls_Back_To_The_Tpa_For_An_Unknown_Tfm()
    {
        var refAssemblies
            = FrameworkReferences.RefAssemblies(
                new TargetFramework(
                    "net99.9"));

        Assert.NotEmpty(
            refAssemblies);
    }

    [Fact]
    public void RefAssemblies_Yields_A_Non_Empty_Bcl_Set_For_The_Running_Tfm()
    {
        var refAssemblies
            = FrameworkReferences.RefAssemblies(
                new TargetFramework(
                    "net9.0"));

        Assert.NotEmpty(
            refAssemblies);

        Assert.All(
            refAssemblies,
            path => Assert.EndsWith(".dll", path));
    }
}
