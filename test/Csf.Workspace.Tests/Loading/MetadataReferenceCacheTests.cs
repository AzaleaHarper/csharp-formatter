using Csf.Workspace.Loading;
using Xunit;

namespace Csf.Workspace.Tests.Loading;

public sealed class MetadataReferenceCacheTests
{
    [Fact]
    public void Get_Returns_The_Same_Instance_For_The_Same_Path()
    {
        // Any always-present DLL works; the running test assembly's location is one.
        var dllPath
            = typeof(MetadataReferenceCacheTests)
                .Assembly
                .Location;

        var first
            = MetadataReferenceCache
                .Get(
                    dllPath);

        var second
            = MetadataReferenceCache
                .Get(
                    dllPath);

        Assert
            .Same(
                first,
                second);
    }
}
