using Csf.Workspace.Loading;
using Xunit;

namespace Csf.Workspace.Tests.Loading;

public sealed class MetadataReferenceCacheTests
{
    [Fact]
    public void Get_Decodes_Again_When_The_File_Changed_In_Place()
    {
        var directory
            = Directory
                .CreateTempSubdirectory(
                    "csf-metadata-cache-");

        try
        {
            var dllPath
                = Path
                    .Combine(
                        directory
                            .FullName,
                        "Rebuilt.dll");

            // Two real assemblies stand in for a DLL before and after a rebuild.
            var before
                = typeof(MetadataReferenceCacheTests)
                    .Assembly
                    .Location;

            var after
                = typeof(MetadataReferenceCache)
                    .Assembly
                    .Location;

            File
                .Copy(
                    before,
                    dllPath);

            File
                .SetLastWriteTimeUtc(
                    dllPath,
                    new DateTime(
                        2026,
                        1,
                        1,
                        0,
                        0,
                        0,
                        DateTimeKind.Utc));

            var first
                = MetadataReferenceCache
                    .Get(
                        dllPath);

            Assert
                .Same(
                    first,
                    MetadataReferenceCache
                        .Get(
                            dllPath));

            File
                .Copy(
                    after,
                    dllPath,
                    overwrite: true);

            File
                .SetLastWriteTimeUtc(
                    dllPath,
                    new DateTime(
                        2026,
                        1,
                        2,
                        0,
                        0,
                        0,
                        DateTimeKind.Utc));

            var second
                = MetadataReferenceCache
                    .Get(
                        dllPath);

            Assert
                .NotSame(
                    first,
                    second);

            Assert
                .Same(
                    second,
                    MetadataReferenceCache
                        .Get(
                            dllPath));
        }
        finally
        {
            directory
                .Delete(
                    recursive: true);
        }
    }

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
