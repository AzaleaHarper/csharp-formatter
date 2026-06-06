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
    public void RefAssemblies_Reports_Accurate_For_The_Running_Net_Ref_Pack()
    {
        // The running TFM resolves a real annotated ref pack on disk, so the references are
        // ACCURATE and the floor must NOT fire — RedundantNullForgiving keeps its full fold.
        FrameworkReferences.RefAssemblies(
            out var referencesAreApproximate,
            new TargetFramework(
                "net9.0"));

        Assert.False(
            referencesAreApproximate);
    }

    [Fact]
    public void RefAssemblies_Reports_Approximate_For_A_NetN_Whose_Ref_Pack_Is_Absent()
    {
        // net99.9 parses as net{N}.{M} yet no major-99 ref pack is installed, so resolution
        // STILL falls back to the host TPA. Reading the ACTUAL fallback (not re-deriving from the
        // moniker) is what makes the signal correct here — a moniker-only check would wrongly call
        // this accurate.
        var refAssemblies
            = FrameworkReferences.RefAssemblies(
                out var referencesAreApproximate,
                new TargetFramework(
                    "net99.9"));

        Assert.NotEmpty(
            refAssemblies);

        Assert.True(
            referencesAreApproximate);
    }

    [Fact]
    public void RefAssemblies_Reports_Approximate_For_A_Non_NetN_Moniker()
    {
        // netstandard2.0's true reference facade is SDK-injected and absent from disk, so csf
        // falls back to the host runtime's TPA (net9's annotated BCL) — an APPROXIMATE stand-in.
        // The signal must report that fallback so the nullable-sensitive removal rules gate
        // conservatively (spec § 6 host-fallback floor).
        var refAssemblies
            = FrameworkReferences.RefAssemblies(
                out var referencesAreApproximate,
                new TargetFramework(
                    "netstandard2.0"));

        Assert.NotEmpty(
            refAssemblies);

        Assert.True(
            referencesAreApproximate);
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
