using Csf.Workspace.Loading;
using Xunit;

namespace Csf.Workspace.Tests.Loading;

public sealed class ProjectLoaderReferenceDedupTests
{
    [Fact]
    public void DeduplicateBySimpleAssemblyName_Preserves_The_First_Occurrence_Of_Each_Name()
    {
        var deduped
            = ProjectLoader
                .DeduplicateBySimpleAssemblyName(
                    [
                        "/a/System.Runtime.dll",
                        "/b/System.Runtime.dll",
                        "/a/Newtonsoft.Json.dll"
                    ]);

        Assert
            .Equal(
                [
                    "/a/System.Runtime.dll",
                    "/a/Newtonsoft.Json.dll"
                ],
                deduped);
    }

    [Fact]
    public void ReferencesFor_Keeps_The_Ref_Pack_Copy_When_A_Package_Ships_A_Same_Named_Facade()
    {
        // Simulate the netstandard-facade-vs-ref-pack collision: two DLLs share
        // the simple assembly name "System.Runtime" but live in different
        // directories. The ref-pack copy must win because it was added first.
        var directoryInfo
            = Directory.CreateTempSubdirectory();

        try
        {
            var refPackDirectory
                = Directory
                    .CreateDirectory(
                        Path
                            .Combine(
                                directoryInfo
                                    .FullName,
                                "refpack",
                                "ref",
                                "net9.0"))
                    .FullName;

            var facadeDirectory
                = Directory
                    .CreateDirectory(
                        Path
                            .Combine(
                                directoryInfo
                                    .FullName,
                                "package",
                                "ref",
                                "netstandard1.5"))
                    .FullName;

            var refPackDll
                = Path
                    .Combine(
                        refPackDirectory,
                        "System.Runtime.dll");

            var facadeDll
                = Path
                    .Combine(
                        facadeDirectory,
                        "System.Runtime.dll");

            File
                .WriteAllBytes(
                    refPackDll,
                    []);

            File
                .WriteAllBytes(
                    facadeDll,
                    []);

            // The dedup helper takes the ordered candidate list and returns
            // the deduped list. Ref-pack (first) wins.
            var deduped
                = ProjectLoader
                    .DeduplicateBySimpleAssemblyName(
                        [
                            refPackDll,
                            facadeDll
                        ]);

            Assert
                .Contains(
                    refPackDll,
                    deduped);

            Assert
                .DoesNotContain(
                    facadeDll,
                    deduped);
        }
        finally
        {
            directoryInfo
                .Delete(
                    recursive: true);
        }
    }
}
