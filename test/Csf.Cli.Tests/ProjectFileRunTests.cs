using System.Text;
using Xunit;

namespace Csf.Cli.Tests;

/// <summary>
/// A project file as a user meets it on the command line (spec § 16): the same options,
/// reports and exit codes as a <c>.cs</c> file.
/// </summary>
[Collection("DaemonParity")]
public sealed class ProjectFileRunTests
    : IAsyncLifetime,
    IDisposable
{
    private const string Formatted
        = "<Project>\n  <Import Project=\"a\"/>\n</Project>\n";

    private const string Unformatted
        = "<Project>\n    <Import\n        Project=\"a\" />\n</Project>";

    private readonly TempGitRepository _repository
        = new();

    private readonly string _runtimeDirectory
        = Directory.CreateTempSubdirectory("csf-projects-rt-")
            .FullName;

    [Fact]
    public async Task A_Walk_Formats_Project_Files_Beside_Code()
    {
        string[] names
            =
            [
                "A/A.csproj",
                "B.vbproj",
                "C.sqlproj",
                "D.proj",
                "Directory.Build.props",
                "E.targets",
            ];

        foreach (var name in names)
        {
            _repository.Write(
                name,
                Unformatted);
        }

        _repository.Write(
            "All.slnx",
            "<Solution><Project Path=\"A/A.csproj\" /></Solution>");

        _repository.Write(
            "B.cs",
            "public class B{}");

        // Not files csf formats.
        _repository.Write(
            "F.fsproj",
            Unformatted);

        _repository.Write(
            "G.config",
            Unformatted);

        var run
            = await RunAsync(
                "--no-daemon",
                "--no-workspace",
                ".");

        Assert.True(
            run.ExitCode == 0,
            run.ToString());

        foreach (var name in names)
        {
            Assert.Contains(
                $"formatted: {name}\n",
                run.StandardOutput,
                StringComparison.Ordinal);

            Assert.Equal(
                $"\uFEFF{Formatted}",
                Text(name));
        }

        Assert.Equal(
            "\uFEFF<Solution>\n  <Project Path=\"A/A.csproj\"/>\n</Solution>\n",
            Text("All.slnx"));

        Assert.StartsWith(
            "\uFEFFpublic class B",
            Text("B.cs"),
            StringComparison.Ordinal);

        Assert.Equal(
            Unformatted,
            Text("F.fsproj"));

        Assert.Equal(
            Unformatted,
            Text("G.config"));

        var again
            = await RunAsync(
                "--no-daemon",
                "--no-workspace",
                "--check",
                ".");

        Assert.True(
            again.ExitCode == 0,
            again.ToString());
    }

    [Fact]
    public async Task Check_And_Diff_Report_A_Project_File_And_Write_Nothing()
    {
        _repository.Write(
            "A.csproj",
            Unformatted);

        var run
            = await RunAsync(
                "--no-daemon",
                "--check",
                "--diff",
                "A.csproj");

        Assert.True(
            run.ExitCode == 1,
            run.ToString());

        Assert.StartsWith(
            "would format: A.csproj\ndiff --git a/A.csproj b/A.csproj\n",
            run.StandardOutput,
            StringComparison.Ordinal);

        Assert.Contains(
            "\n+  <Import Project=\"a\"/>\n",
            run.StandardOutput,
            StringComparison.Ordinal);

        Assert.Equal(
            Unformatted,
            Text("A.csproj"));
    }

    [Fact]
    public async Task Crlf_And_A_Mark_Stay_Whatever_The_Editorconfig_Says()
    {
        _repository.Write(
            ".editorconfig",
            "root = true\n[*]\ncharset = utf-8\nend_of_line = lf\ninsert_final_newline = false\nindent_size = 8\n");

        _repository.Write(
            "A.csproj",
            $"\uFEFF{Unformatted.Replace("\n", "\r\n", StringComparison.Ordinal)}");

        var run
            = await RunAsync(
                "--no-daemon",
                "A.csproj");

        Assert.True(
            run.ExitCode == 0,
            run.ToString());

        Assert.Equal(
            $"\uFEFF{Formatted.Replace("\n", "\r\n", StringComparison.Ordinal)}",
            Text("A.csproj"));

        var again
            = await RunAsync(
                "--no-daemon",
                "--check",
                "A.csproj");

        Assert.True(
            again.ExitCode == 0,
            again.ToString());
    }

    public void Dispose()
        => _repository.Dispose();

    public async Task DisposeAsync()
    {
        try
        {
            await RunAsync(
                "daemon",
                "--stop");
        }
        catch (TimeoutException)
        {
        }

        DaemonProcesses.Kill(
            DaemonProcesses.WithRuntimeDirectory(_runtimeDirectory));

        Directory.Delete(
            _runtimeDirectory,
            recursive: true);
    }

    [Fact]
    public async Task Editorconfig_Turns_The_Sort_Off()
    {
        const string Text1
            = "<Project>\n  <ItemGroup>\n    <PackageReference Include=\"b\"/>\n    <PackageReference Include=\"a\"/>\n  </ItemGroup>\n</Project>\n";

        _repository.Write(
            ".editorconfig",
            "root = true\n[Kept.props]\ncsf_rule_sort_references = false\n");

        _repository.Write(
            "Kept.props",
            Text1);

        _repository.Write(
            "Sorted.props",
            Text1);

        var run
            = await RunAsync(
                "--no-daemon",
                ".");

        Assert.True(
            run.ExitCode == 0,
            run.ToString());

        Assert.Equal(
            Text1,
            Text("Kept.props"));

        Assert.True(
            Text("Sorted.props")
                .IndexOf(
                    "\"a\"",
                    StringComparison.Ordinal)
                < Text("Sorted.props")
                    .IndexOf(
                        "\"b\"",
                        StringComparison.Ordinal));
    }

    public Task InitializeAsync()
    {
        _repository.Write(
            "Base.cs",
            "\uFEFFpublic class Base\n{\n}\n");

        _repository.Stage(".");

        _repository.Commit("base");

        return Task.CompletedTask;
    }

    [Fact]
    public async Task Skipped_And_Generated_Files_Stay_Byte_For_Byte()
    {
        _repository.Write(
            ".editorconfig",
            "root = true\n[Old.props]\ngenerated_code = true\n[Own.props]\ngenerated_code = false\n");

        _repository.Write(
            "Old.props",
            Unformatted);

        _repository.Write(
            "Own.props",
            $"<!-- <auto-generated/> -->\n{Unformatted}");

        _repository.Write(
            "Skipped.csproj",
            $"<!-- @csformat-skip: vendored -->\n{Unformatted}<");

        _repository.Write(
            "Tool.targets",
            $"<?xml version=\"1.0\"?>\n<!-- <auto-generated> by a tool -->\n{Unformatted}");

        var run
            = await RunAsync(
                "--no-daemon",
                "Old.props",
                "Own.props",
                "Skipped.csproj",
                "Tool.targets");

        Assert.True(
            run.ExitCode == 0,
            run.ToString());

        Assert.Equal(
            "formatted: Own.props\n1 changed\n",
            run.StandardOutput);
    }

    [Fact]
    public async Task Staged_And_Since_Take_Project_Files()
    {
        _repository.Write(
            "A.csproj",
            Unformatted);

        _repository.Stage("A.csproj");

        foreach (string[] options in new string[][]
            {
                [
                    "--staged",
                ],
                [
                    "--since",
                    "HEAD",
                ],
            })
        {
            var run
                = await RunAsync(
                    [
                        "--no-daemon",
                        "--check",
                        ..options,
                    ]);

            Assert.True(
                run.ExitCode == 1,
                run.ToString());

            Assert.Equal(
                "would format: A.csproj\n1 would change\n",
                run.StandardOutput);
        }
    }

    [Fact]
    public async Task Standard_Input_Is_A_Project_File_By_Its_Path_In_Process_And_Through_The_Daemon()
    {
        foreach (string[] options in new string[][]
            {
                [
                    "--no-daemon",
                ],
                [],
                [],
            })
        {
            var run
                = await CsfProcess.RunAsync(
                    _repository.Root,
                    [
                        ..options,
                        "--stdin",
                        "New.csproj",
                    ],
                    _runtimeDirectory,
                    standardInput: Unformatted);

            Assert.True(
                run.ExitCode == 0,
                run.ToString());

            Assert.Equal(
                Formatted,
                run.StandardOutput);

            Assert.DoesNotContain(
                "daemon unavailable",
                run.StandardError,
                StringComparison.Ordinal);
        }
    }

    // The clean-file memo of a daemon must not answer for a project file that changed.
    [Fact]
    public async Task The_Daemon_Formats_A_Project_File_Again_After_It_Changed()
    {
        for (var round = 0;
             round < 3;
             round++)
        {
            _repository.Write(
                "A.props",
                Unformatted);

            var run
                = await RunAsync("A.props");

            Assert.True(
                run.ExitCode == 0,
                run.ToString());

            Assert.Equal(
                $"\uFEFF{Formatted}",
                Text("A.props"));

            var clean
                = await RunAsync(
                    "--check",
                    "A.props");

            Assert.True(
                clean.ExitCode == 0,
                clean.ToString());
        }
    }

    [Fact]
    public async Task What_Is_No_Project_Is_Left_With_A_Warning()
    {
        _repository.Write(
            "A.props",
            "key = value\n");

        _repository.Write(
            "B.targets",
            "<Rules />\n");

        _repository.Write(
            "C.props",
            "<Project>\r\n<A/>\n</Project>\n");

        var run
            = await RunAsync(
                "--no-daemon",
                ".");

        Assert.True(
            run.ExitCode == 0,
            run.ToString());

        Assert.Contains(
            "A.props: left unchanged: the file is not XML",
            run.StandardError,
            StringComparison.Ordinal);

        Assert.Contains(
            "B.targets: left unchanged: its root element is <Rules>",
            run.StandardError,
            StringComparison.Ordinal);

        Assert.Contains(
            "C.props",
            run.StandardError,
            StringComparison.Ordinal);

        Assert.Equal(
            "key = value\n",
            Text("A.props"));

        Assert.Equal(
            "<Rules />\n",
            Text("B.targets"));

        Assert.Equal(
            "<Project>\r\n<A/>\n</Project>\n",
            Text("C.props"));
    }

    [Fact]
    public async Task Xml_That_Is_Not_Well_Formed_Is_An_Error_With_Its_Line()
    {
        const string Broken
            = "<Project>\n  <A>\n</Project>\n";

        _repository.Write(
            "A.csproj",
            Broken);

        var run
            = await RunAsync(
                "--no-daemon",
                "A.csproj");

        Assert.True(
            run.ExitCode == 2,
            run.ToString());

        Assert.StartsWith(
            "error: A.csproj:3:3: parse error: ",
            run.StandardError,
            StringComparison.Ordinal);

        Assert.Equal(
            Broken,
            Text("A.csproj"));
    }

    private Task<CsfRun> RunAsync(
        params string[] arguments)
        => CsfProcess.RunAsync(
            _repository.Root,
            arguments,
            _runtimeDirectory);

    // With its byte-order mark, when it has one.
    private string Text(
        string path)
        => Encoding.UTF8
            .GetString(
                File.ReadAllBytes(
                    _repository.Path(path)));
}
