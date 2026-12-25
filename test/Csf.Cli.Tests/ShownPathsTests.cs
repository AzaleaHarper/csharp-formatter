using Xunit;

namespace Csf.Cli.Tests;

/// <summary>
/// How a run names a file in its lines: as the path that chose it was typed. Nothing here
/// touches the disk; the folders are names under the temp folder so that the paths are real
/// ones on every system.
/// </summary>
public sealed class ShownPathsTests
{
    private static readonly string Work
        = Path.Combine(
            Path.GetTempPath(),
            "csf-shown-paths",
            "work");

    [Fact]
    public void A_File_No_Path_Names_Is_Shown_From_The_Working_Folder()
    {
        // A caller a reorder rewrites outside the paths given, or a file git reports.
        var caller
            = InWork(
                "other",
                "Use.cs");

        Assert.Equal(
            (Path.Combine(
                 "other",
                 "Use.cs"),
             Path.Combine(
                 "other",
                 "Use.cs")),
            (ShownPaths.For(
                 [],
                 Work)
                 .Of(caller),
             ShownPaths.For(
                 [
                     "src",
                 ],
                 Work)
                 .Of(caller)));
    }

    [Fact]
    public void A_File_No_Path_Names_Is_Shown_From_The_Working_Folder_When_One_Path_Given_Was_Relative()
    {
        // A relative path and an absolute one were typed; the file is under neither (a caller
        // a reorder rewrites elsewhere).
        Assert.Equal(
            Path.Combine(
                "other",
                "Use.cs"),
            ShownPaths.For(
                [
                    "src",
                    InWork("lib"),
                ],
                Work)
                .Of(
                    InWork(
                        "other",
                        "Use.cs")));
    }

    [Fact]
    public void A_File_No_Path_Names_Is_Shown_In_Full_When_Every_Path_Given_Was_Absolute()
    {
        var caller
            = InWork(
                "other",
                "Use.cs");

        Assert.Equal(
            caller,
            ShownPaths.For(
                [
                    InWork("src"),
                ],
                Work)
                .Of(caller));
    }

    [Fact]
    public void A_File_Under_A_Relative_Path_Is_Shown_From_The_Working_Folder()
    {
        var shownPaths
            = ShownPaths.For(
                [
                    "src",
                    Path.Combine(
                        "test",
                        "One.cs"),
                    ".",
                ],
                Work);

        Assert.Equal(
            (Path.Combine(
                 "src",
                 "deep",
                 "A.cs"),
             Path.Combine(
                 "test",
                 "One.cs"),
             "Top.cs"),
            (shownPaths.Of(
                 InWork(
                     "src",
                     "deep",
                     "A.cs")),
             shownPaths.Of(
                 InWork(
                     "test",
                     "One.cs")),
             shownPaths.Of(
                 InWork("Top.cs"))));
    }

    [Fact]
    public void A_File_Under_An_Absolute_Path_Is_Shown_In_Full()
    {
        var file
            = InWork(
                "src",
                "A.cs");

        Assert.Equal(
            (file,
             file),
            (ShownPaths.For(
                 [
                     InWork("src"),
                 ],
                 Work)
                 .Of(file),
             ShownPaths.For(
                 [
                     file,
                 ],
                 Work)
                 .Of(file)));
    }

    [Fact]
    public void A_Folder_Above_The_Working_Folder_Keeps_Its_Dots()
    {
        var workingDirectory
            = InWork("app");

        Assert.Equal(
            Path.Combine(
                "..",
                "lib",
                "A.cs"),
            ShownPaths.For(
                [
                    Path.Combine(
                        "..",
                        "lib"),
                ],
                workingDirectory)
                .Of(
                    InWork(
                        "lib",
                        "A.cs")));
    }

    [Fact]
    public void A_Glob_Counts_As_The_Folder_Its_Walk_Starts_In()
    {
        var file
            = InWork(
                "src",
                "deep",
                "A.cs");

        // Beside each glob stands a path of the other kind, so that the file is named as the
        // glob was typed and not as a file no path names.
        Assert.Equal(
            (Path.Combine(
                 "src",
                 "deep",
                 "A.cs"),
             file),
            (ShownPaths.For(
                 [
                     "src/**/*.cs",
                     InWork("other"),
                 ],
                 Work)
                 .Of(file),
             ShownPaths.For(
                 [
                     $"{InWork("src")}/**/*.cs",
                     "other",
                 ],
                 Work)
                 .Of(file)));
    }

    [Fact]
    public void Each_File_Goes_By_The_Path_That_Names_It()
    {
        // A relative folder, an absolute folder and an absolute file in one run: each file as
        // its own path was typed.
        var namedFile
            = InWork(
                "lib",
                "C.cs");

        var shownPaths
            = ShownPaths.For(
                [
                    "src",
                    InWork("test"),
                    namedFile,
                ],
                Work);

        var testFile
            = InWork(
                "test",
                "B.cs");

        Assert.Equal(
            (Path.Combine(
                 "src",
                 "A.cs"),
             testFile,
             namedFile),
            (shownPaths.Of(
                 InWork(
                     "src",
                     "A.cs")),
             shownPaths.Of(testFile),
             shownPaths.Of(namedFile)));
    }

    [Fact]
    public void One_Folders_Name_At_The_Start_Of_Anothers_Does_Not_Make_It_A_Parent()
    {
        // `src` is no parent of `src2/A.cs`: the file goes by the absolute path that names it.
        var file
            = InWork(
                "src2",
                "A.cs");

        Assert.Equal(
            file,
            ShownPaths.For(
                [
                    "src",
                    InWork("src2"),
                ],
                Work)
                .Of(file));
    }

    private static string InWork(
        params string[] parts)
        => Path.Combine(
            [
                Work,
                ..parts,
            ]);
}
