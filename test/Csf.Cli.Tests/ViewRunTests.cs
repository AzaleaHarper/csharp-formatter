using System.Text;
using Xunit;

namespace Csf.Cli.Tests;

/// <summary>
/// A <c>.cshtml</c> file as a user meets it on the command line (spec § 13): the same options,
/// reports and exit codes as a <c>.cs</c> file.
/// </summary>
[Collection("DaemonParity")]
public sealed class ViewRunTests
    : IAsyncLifetime,
    IDisposable
{
    private const string Formatted
        = "<ul>\n  <li>1</li>\n  <li>2</li>\n</ul>\n";

    private const string Unformatted
        = "<ul><li>1</li>\n<li>2</li></ul>\n";

    private readonly TempGitRepository _repository
        = new();

    private readonly string _runtimeDirectory
        = Directory.CreateTempSubdirectory("csf-views-rt-")
            .FullName;

    [Fact]
    public async Task A_Walk_Formats_Views_Beside_Code()
    {
        _repository.Write(
            "Views/A.cshtml",
            Unformatted);

        _repository.Write(
            "B.cs",
            "public class B{}");

        // Not a view csf formats.
        _repository.Write(
            "C.razor",
            Unformatted);

        var run
            = await RunAsync(
                "--no-daemon",
                ".");

        Assert.True(
            run.ExitCode == 0,
            run.ToString());

        Assert.Contains(
            "formatted: Views/A.cshtml",
            run.StandardOutput,
            StringComparison.Ordinal);

        Assert.Equal(
            $"\uFEFF{Formatted}",
            Text("Views/A.cshtml"));

        Assert.StartsWith(
            "\uFEFFpublic class B",
            Text("B.cs"),
            StringComparison.Ordinal);

        Assert.Equal(
            Unformatted,
            Text("C.razor"));
    }

    [Fact]
    public async Task Check_And_Diff_Report_A_View_And_Write_Nothing()
    {
        _repository.Write(
            "A.cshtml",
            Unformatted);

        var run
            = await RunAsync(
                "--no-daemon",
                "--check",
                "--diff",
                "A.cshtml");

        Assert.True(
            run.ExitCode == 1,
            run.ToString());

        Assert.StartsWith(
            "would format: A.cshtml\ndiff --git a/A.cshtml b/A.cshtml\n",
            run.StandardOutput,
            StringComparison.Ordinal);

        Assert.Contains(
            "\n+  <li>1</li>\n",
            run.StandardOutput,
            StringComparison.Ordinal);

        Assert.Equal(
            Unformatted,
            Text("A.cshtml"));
    }

    [Fact]
    public async Task Crlf_Stays_And_No_Line_Break_Is_Added_At_The_End()
    {
        _repository.Write(
            "A.cshtml",
            "<ul><li>1</li>\r\n<li>2</li></ul>\r\n<b>3</b>");

        var run
            = await RunAsync(
                "--no-daemon",
                "A.cshtml");

        Assert.True(
            run.ExitCode == 0,
            run.ToString());

        Assert.Equal(
            "\uFEFF<ul>\r\n  <li>1</li>\r\n  <li>2</li>\r\n</ul>\r\n\r\n<b>3</b>",
            Text("A.cshtml"));

        var again
            = await RunAsync(
                "--no-daemon",
                "--check",
                "A.cshtml");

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
    public async Task Editorconfig_Turns_A_Rewrite_Off_Or_The_File_Away()
    {
        _repository.Write(
            ".editorconfig",
            "root = true\n[*.cshtml]\ncsf_rule_sort_attributes = false\nindent_size = 8\n[Old.cshtml]\ngenerated_code = true\n");

        _repository.Write(
            "A.cshtml",
            "<a title=\"1\" href=\"2\">3</a>\n");

        _repository.Write(
            "Old.cshtml",
            Unformatted);

        var run
            = await RunAsync(
                "--no-daemon",
                "A.cshtml",
                "Old.cshtml");

        Assert.True(
            run.ExitCode == 0,
            run.ToString());

        Assert.Equal(
            "\uFEFF<a\n  title=\"1\"\n  href=\"2\">3</a>\n",
            Text("A.cshtml"));

        Assert.Equal(
            Unformatted,
            Text("Old.cshtml"));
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

    // `[1, 2]` is C# 12: neither the file nor the view of an older project gets it.
    [Fact]
    public async Task No_CSharp_Newer_Than_The_Project_S_Is_Written()
    {
        _repository.Write(
            "A.csproj",
            """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <TargetFramework>net11.0</TargetFramework>
                <LangVersion>10</LangVersion>
              </PropertyGroup>
            </Project>
            """);

        _repository.Write(
            "A.cshtml",
            "@{ int[] s = { 1, 2 }; }\n<p>@s.Length</p>\n");

        _repository.Write(
            "A.cs",
            "public class A { public int[] S = { 1, 2 }; }\n");

        var run
            = await RunAsync(
                "--no-daemon",
                ".");

        Assert.True(
            run.ExitCode == 0,
            run.ToString());

        Assert.DoesNotContain(
            '[',
            Text("A.cshtml")
                .Replace(
                    "[]",
                    "",
                    StringComparison.Ordinal));

        Assert.DoesNotContain(
            '[',
            Text("A.cs")
                .Replace(
                    "[]",
                    "",
                    StringComparison.Ordinal));
    }

    // One file that keeps its members' order keeps every file's: that a view says so for its
    // own `@functions` says nothing about the classes.
    [Fact]
    public async Task Settings_For_Views_Do_Not_Reach_The_Code()
    {
        _repository.Write(
            ".editorconfig",
            "root = true\n[*.cshtml]\ncsf_reorder_members = false\n");

        _repository.Write(
            "A.cshtml",
            "@functions {\n  void B() { }\n  void A() { }\n}\n");

        _repository.Write(
            "App.csproj",
            "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net11.0</TargetFramework></PropertyGroup></Project>\n");

        _repository.Write(
            "C.cs",
            "public class C\n{\n    public void B()\n    {\n    }\n\n    public void A()\n    {\n    }\n}\n");

        var run
            = await RunAsync(
                "--no-daemon",
                ".");

        Assert.True(
            run.ExitCode == 0,
            run.ToString());

        var code
            = Text("C.cs");

        var view
            = Text("A.cshtml");

        Assert.True(
            code.IndexOf(
                "A()",
                StringComparison.Ordinal)
                < code.IndexOf(
                    "B()",
                    StringComparison.Ordinal),
            code);

        Assert.True(
            view.IndexOf(
                "B()",
                StringComparison.Ordinal)
                < view.IndexOf(
                    "A()",
                    StringComparison.Ordinal),
            view);
    }

    [Fact]
    public async Task Staged_And_Since_Take_Views()
    {
        _repository.Write(
            "A.cshtml",
            Unformatted);

        _repository.Stage("A.cshtml");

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
                "would format: A.cshtml\n1 would change\n",
                run.StandardOutput);
        }
    }

    [Fact]
    public async Task Standard_Input_Is_A_View_By_Its_Path_In_Process_And_Through_The_Daemon()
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
                        "New.cshtml",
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

    // The clean-file memo of a daemon must not answer for a view that changed.
    [Fact]
    public async Task The_Daemon_Formats_A_View_Again_After_It_Changed()
    {
        for (var round = 0;
             round < 3;
             round++)
        {
            _repository.Write(
                "A.cshtml",
                Unformatted);

            var run
                = await RunAsync("A.cshtml");

            Assert.True(
                run.ExitCode == 0,
                run.ToString());

            Assert.Equal(
                $"\uFEFF{Formatted}",
                Text("A.cshtml"));

            var clean
                = await RunAsync(
                    "--check",
                    "A.cshtml");

            Assert.True(
                clean.ExitCode == 0,
                clean.ToString());
        }
    }

    [Fact]
    public async Task What_Razor_Cannot_Read_Is_An_Error_With_Its_Line()
    {
        _repository.Write(
            "A.cshtml",
            "<b>1</b>\n@if (a) {\n");

        var run
            = await RunAsync(
                "--no-daemon",
                "A.cshtml");

        Assert.True(
            run.ExitCode == 2,
            run.ToString());

        Assert.StartsWith(
            "error: A.cshtml:2: parse error: RZ1006: ",
            run.StandardError,
            StringComparison.Ordinal);

        Assert.Equal(
            "<b>1</b>\n@if (a) {\n",
            Text("A.cshtml"));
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
