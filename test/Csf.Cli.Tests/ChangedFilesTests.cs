using Xunit;

namespace Csf.Cli.Tests;

/// <summary>
/// <see cref="ChangedFiles"/> against a real git repository: what <c>--staged</c> and
/// <c>--since</c> take and leave out, and how a path outside a repository fails.
/// </summary>
public sealed class ChangedFilesTests
    : IDisposable
{
    private const string Source
        = "namespace N;\n\npublic class C\n{\n}\n";

    private readonly TempGitRepository _repository
        = new();

    public ChangedFilesTests()
    {
        _repository
            .Write(
                "Lib/A.cs",
                Source);

        _repository
            .Write(
                "Lib/B.cs",
                Source);

        _repository
            .Write(
                "Lib/Gone.cs",
                Source);

        _repository
            .Write(
                "Lib/notes.txt",
                "x\n");

        _repository
            .Stage(
                ".");

        _repository
            .Commit(
                "base");
    }

    [Fact]
    public void A_Deleted_File_Is_Not_Listed()
    {
        _repository
            .Git(
                "rm",
                "-q",
                "--",
                "Lib/Gone.cs");

        Assert
            .Empty(
                Staged());
    }

    [Fact]
    public void A_Path_Outside_A_Repository_Is_An_Error()
    {
        var outside
            = Directory
                .CreateTempSubdirectory(
                    "csf-no-git-")
                .FullName;

        try
        {
            var exception
                = Assert
                    .Throws<InvalidOperationException>(
                        () => ChangedFiles
                            .Discover(
                                outside,
                                since: null));

            Assert
                .Contains(
                    "not in a git repository",
                    exception
                        .Message,
                    StringComparison.Ordinal);
        }
        finally
        {
            Directory
                .Delete(
                    outside,
                    recursive: true);
        }
    }

    [Fact]
    public void A_Path_That_Is_Not_There_Is_An_Error()
        => Assert
            .Throws<FileNotFoundException>(
                () => ChangedFiles
                    .Discover(
                        _repository
                            .Path(
                                "Missing"),
                        since: null));

    [Fact]
    public void A_Revision_Git_Does_Not_Know_Is_An_Error()
    {
        var exception
            = Assert
                .Throws<InvalidOperationException>(
                    () => ChangedFiles
                        .Discover(
                            _repository
                                .Root,
                            "no-such-revision"));

        Assert
            .Contains(
                "could not list the changes",
                exception
                    .Message,
                StringComparison.Ordinal);
    }

    [Fact]
    public void A_Revision_That_Starts_With_A_Dash_Is_A_Revision_To_Git_Not_An_Option()
    {
        var exception
            = Assert
                .Throws<InvalidOperationException>(
                    () => ChangedFiles
                        .Discover(
                            _repository
                                .Root,
                            "--output=written-by-git"));

        Assert
            .Contains(
                "could not list the changes",
                exception
                    .Message,
                StringComparison.Ordinal);

        Assert
            .False(
                File
                    .Exists(
                        _repository
                            .Path(
                                "written-by-git")));
    }

    [Fact]
    public void A_Staged_File_Deleted_From_The_Working_Tree_Is_Skipped()
    {
        Change(
            "Lib/Gone.cs");

        _repository
            .Stage(
                "Lib/Gone.cs");

        File
            .Delete(
                _repository
                    .Path(
                        "Lib/Gone.cs"));

        Assert
            .Empty(
                Staged());
    }

    [Fact]
    public void A_Staged_File_Outside_The_Path_Is_Left_Out()
    {
        _repository
            .Write(
                "Other/D.cs",
                Source);

        _repository
            .Stage(
                "Other/D.cs");

        Change(
            "Lib/A.cs");

        _repository
            .Stage(
                "Lib/A.cs");

        Assert
            .Equal(
                [
                    _repository
                        .Path(
                            "Lib/A.cs")
                ],
                ChangedFiles
                    .Discover(
                        _repository
                            .Path(
                                "Lib"),
                        since: null));
    }

    [Fact]
    public void An_Unstaged_Change_Is_Not_Staged()
    {
        Change(
            "Lib/A.cs");

        _repository
            .Stage(
                "Lib/A.cs");

        Change(
            "Lib/B.cs");

        Assert
            .Equal(
                [
                    _repository
                        .Path(
                            "Lib/A.cs")
                ],
                Staged());
    }

    public void Dispose()
        => _repository
            .Dispose();

    [Fact]
    public void Since_Lists_Committed_And_Working_Tree_Changes_But_No_Untracked_File()
    {
        var baseRevision
            = _repository
                .Git(
                    "rev-parse",
                    "HEAD")
                .Trim();

        Change(
            "Lib/A.cs");

        _repository
            .Stage(
                "Lib/A.cs");

        _repository
            .Commit(
                "change A");

        Change(
            "Lib/B.cs");

        _repository
            .Write(
                "Lib/Untracked.cs",
                Source);

        Assert
            .Equal(
                [
                    _repository
                        .Path(
                            "Lib/A.cs"),
                    _repository
                        .Path(
                            "Lib/B.cs")
                ],
                ChangedFiles
                    .Discover(
                        _repository
                            .Root,
                        baseRevision));
    }

    [Fact]
    public void Staged_Keeps_To_The_One_File_When_The_Path_Names_One()
    {
        Change(
            "Lib/A.cs");

        Change(
            "Lib/B.cs");

        _repository
            .Stage(
                ".");

        Assert
            .Equal(
                [
                    _repository
                        .Path(
                            "Lib/B.cs")
                ],
                ChangedFiles
                    .Discover(
                        _repository
                            .Path(
                                "Lib/B.cs"),
                        since: null));
    }

    private void Change(
        string relative)
        => File
            .AppendAllText(
                _repository
                    .Path(
                        relative),
                "// changed\n");

    [Fact]
    public void Staged_Lists_A_New_File_And_Not_A_Non_Source_One()
    {
        _repository
            .Write(
                "Lib/New.cs",
                Source);

        _repository
            .Write(
                "Lib/notes.txt",
                "y\n");

        _repository
            .Stage(
                ".");

        Assert
            .Equal(
                [
                    _repository
                        .Path(
                            "Lib/New.cs")
                ],
                Staged());
    }

    private IReadOnlyList<string> Staged()
        => ChangedFiles
            .Discover(
                _repository
                    .Root,
                since: null);
}
