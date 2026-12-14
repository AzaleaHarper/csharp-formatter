using System.Diagnostics;
using System.Text;
using Xunit;

namespace Csf.Cli.Tests;

/// <summary>
/// The daemon is csf's default path, so it must format exactly as csf does in-process: any
/// difference is a defect. Each test writes one layout twice, formats one copy with
/// <c>csf --no-daemon</c> and the other through a running daemon, then compares every file,
/// both output streams and the exit code. Both runs start the built csf binary as a separate
/// process, as a user runs it, from the copy's folder with relative paths. The daemon runs on a
/// private runtime folder, with verify sampling off so a result never depends on chance.
/// </summary>
[Collection("DaemonParity")]
public sealed class DaemonParityTests
    : IAsyncLifetime
{
    // A file-scoped namespace needs C# 10, so at C# 7.3 csf must keep the block.
    private const string BlockNamespace
        = "namespace N\n{\n    public class A\n    {\n            public int F() => 1;\n    }\n}\n";

    private const string Calc
        = "namespace P;\npublic static class Calc\n{\n    public static int Sub(int b, int a) => a - b;\n}\n";

    private const string Csharp73Project
        = """
        <Project Sdk="Microsoft.NET.Sdk">
          <PropertyGroup>
            <TargetFramework>net11.0</TargetFramework>
            <LangVersion>7.3</LangVersion>
          </PropertyGroup>
        </Project>
        """;

    // The C# version comes from the environment, which MSBuild reads as properties.
    private const string EnvironmentVersionProject
        = """
        <Project Sdk="Microsoft.NET.Sdk">
          <PropertyGroup>
            <TargetFramework>net11.0</TargetFramework>
            <LangVersion>$(PARITY_LANG_VERSION)</LangVersion>
          </PropertyGroup>
        </Project>
        """;

    private const string Misindented
        = "namespace N;\n\npublic class B\n{\n        public int F() => 1;\n}\n";

    private const string Project
        = """
        <Project Sdk="Microsoft.NET.Sdk">
          <PropertyGroup>
            <TargetFramework>net11.0</TargetFramework>
          </PropertyGroup>
        </Project>
        """;

    private const string Use
        = "namespace P;\npublic static class Use\n{\n    public static int Run() => Calc.Sub(1, 2);\n}\n";

    private Process? _daemon;

    private readonly StringBuilder _daemonOutput
        = new();

    private readonly string _root
        = Directory
            .CreateTempSubdirectory(
                "csf-parity-")
            .FullName;

    private string RuntimeDirectory
        => Path
            .Combine(
                _root,
                "runtime");

    [Fact]
    public Task A_Generated_File_In_A_Sub_Folder_Is_Left_As_It_Is()
        => AssertParityAsync(
            new Dictionary<string, string>
            {
                ["App.csproj"] = Project,
                ["sub/.editorconfig"] = "[*.cs]\ngenerated_code = true\n",
                ["sub/G.cs"] = Misindented,
            },
            [
                "sub/G.cs"
            ]);

    [Fact]
    public Task A_Nested_Project_Is_Read_At_Its_Csharp_Version()
        => AssertParityAsync(
            new Dictionary<string, string>
            {
                ["src/App/App.csproj"] = Csharp73Project,
                ["src/App/A.cs"] = BlockNamespace,
            },
            [
                "src/App/A.cs"
            ]);

    [Fact]
    public Task A_Parameter_Reorder_Rewrites_The_Caller_In_Another_File()
        => AssertParityAsync(
            new Dictionary<string, string>
            {
                ["P.csproj"] = Project,
                ["Calc.cs"] = Calc,
                ["Use.cs"] = Use,
            },
            [
                "Calc.cs",
                "Use.cs"
            ]);

    [Fact]
    public Task A_Project_At_The_Root_Is_Read_At_Its_Csharp_Version()
        => AssertParityAsync(
            new Dictionary<string, string>
            {
                ["App.csproj"] = Csharp73Project,
                ["A.cs"] = BlockNamespace,
            },
            [
                "A.cs"
            ]);

    [Fact]
    public Task A_Project_Reads_The_Environment_Of_The_Caller()
        => AssertParityAsync(
            new Dictionary<string, string>
            {
                ["App.csproj"] = EnvironmentVersionProject,
                ["A.cs"] = BlockNamespace,
            },
            [
                "A.cs"
            ],
            new Dictionary<string, string>
            {
                ["PARITY_LANG_VERSION"] = "7.3",
            });

    [Fact]
    public Task A_Solution_At_The_Root_Has_Its_Nested_Project_Read_At_Its_Csharp_Version()
        => AssertParityAsync(
            new Dictionary<string, string>
            {
                ["App.slnx"]
                    = "<Solution>\n  <Project Path=\"src/App/App.csproj\" />\n</Solution>\n",
                ["src/App/App.csproj"] = Csharp73Project,
                ["src/App/A.cs"] = BlockNamespace,
            },
            [
                "src/App/A.cs"
            ]);

    [Fact]
    public Task A_Sub_Folder_Editorconfig_Applies_To_Its_Files()
        => AssertParityAsync(
            new Dictionary<string, string>
            {
                ["App.csproj"] = Project,
                [".editorconfig"] = "root = true\n\n[*.cs]\nindent_size = 4\n",
                ["sub/.editorconfig"] = "[*.cs]\nindent_size = 2\n",
                ["sub/B.cs"] = Misindented,
            },
            [
                "sub/B.cs"
            ]);

    [Fact]
    public Task Check_Mode_Reports_On_The_Same_Stream_With_The_Same_Exit_Code()
        => AssertParityAsync(
            new Dictionary<string, string>
            {
                ["App.csproj"] = Project,
                ["B.cs"] = Misindented,
            },
            [
                "--check",
                "B.cs"
            ]);

    public async Task DisposeAsync()
    {
        try
        {
            await CsfProcess
                .RunAsync(
                    _root,
                    [
                        "daemon",
                        "--stop"
                    ],
                    RuntimeDirectory);
        }
        catch (TimeoutException)
        {
            // The daemon is killed below.
        }

        if (_daemon is
            {
                HasExited: false
            })
        {
            _daemon
                .Kill(
                    entireProcessTree: true);

            await _daemon
                .WaitForExitAsync();
        }

        _daemon
            ?.Dispose();

        Directory
            .Delete(
                _root,
                recursive: true);
    }

    public async Task InitializeAsync()
    {
        Directory
            .CreateDirectory(
                RuntimeDirectory);

        var startInfo
            = CsfProcess
                .StartInfo(
                    _root,
                    [
                        "daemon",
                        "--verify",
                        "0"
                    ],
                    RuntimeDirectory);

        _daemon
            = Process
                .Start(
                    startInfo)
                ?? throw new InvalidOperationException(
                    "csf daemon did not start");

        // Drained as it comes: a daemon blocked on a full pipe would stop answering.
        _daemon
            .OutputDataReceived
            += (_, line) => Append(line.Data);

        _daemon
            .ErrorDataReceived
            += (_, line) => Append(line.Data);

        _daemon
            .BeginOutputReadLine();

        _daemon
            .BeginErrorReadLine();

        var socketPath
            = Path
                .Combine(
                    RuntimeDirectory,
                    "csf",
                    "global.sock");

        var deadline
            = DateTime
                .UtcNow
                .AddSeconds(
                    30);

        while (!File
            .Exists(
                socketPath))
        {
            if (_daemon
                    .HasExited
                || DateTime.UtcNow > deadline)
            {
                throw new InvalidOperationException(
                    $"csf daemon did not open {socketPath}: {DaemonOutput()}");
            }

            await Task
                .Delay(
                    50);
        }
    }

    private void Append(
        string? line)
    {
        if (line is null)
        {
            return;
        }

        lock (_daemonOutput)
        {
            _daemonOutput
                .AppendLine(
                    line);
        }
    }

    [Fact]
    public Task No_Workspace_Formats_Without_The_Project()
        => AssertParityAsync(
            new Dictionary<string, string>
            {
                ["App.csproj"] = Csharp73Project,
                ["A.cs"] = BlockNamespace,
            },
            [
                "--no-workspace",
                "A.cs"
            ]);

    // Formats one copy of the layout in-process and the other through the daemon, and
    // compares everything a user sees: the files, stdout, stderr and the exit code. Both
    // runs get `environment`; the daemon was started without it.
    private async Task AssertParityAsync(
        IReadOnlyDictionary<string, string> layout,
        IReadOnlyList<string> arguments,
        IReadOnlyDictionary<string, string>? environment = null)
    {
        var inProcessCopy
            = WriteLayout(
                "in-process",
                layout);

        var daemonCopy
            = WriteLayout(
                "daemon",
                layout);

        var inProcess
            = await CsfProcess
                .RunAsync(
                    inProcessCopy,
                    [
                        "--no-daemon",
                        ..arguments
                    ],
                    RuntimeDirectory,
                    environment);

        var throughDaemon
            = await CsfProcess
                .RunAsync(
                    daemonCopy,
                    arguments,
                    RuntimeDirectory,
                    environment);

        var context
            = $"in-process:\n{inProcess}\nthrough the daemon:\n{throughDaemon}\ndaemon log:\n{DaemonOutput()}";

        Assert
            .True(
                inProcess.ExitCode == throughDaemon.ExitCode,
                $"exit codes differ\n{context}");

        // csf formats files in parallel and reports each as it finishes, so only the order of
        // the lines within a stream may differ between two runs.
        Assert
            .True(
                Lines(
                    inProcess.StandardOutput)
                    .SequenceEqual(
                        Lines(
                            throughDaemon.StandardOutput)),
                $"stdout differs\n{context}");

        Assert
            .True(
                Lines(
                    inProcess.StandardError)
                    .SequenceEqual(
                        Lines(
                            throughDaemon.StandardError)),
                $"stderr differs\n{context}");

        Assert
            .Equal(
                Tree(
                    inProcessCopy),
                Tree(
                    daemonCopy));
    }

    private string WriteLayout(
        string copy,
        IReadOnlyDictionary<string, string> layout)
    {
        var folder
            = Path
                .Combine(
                    _root,
                    copy);

        foreach (var (relativePath, text) in layout)
        {
            var path
                = Path
                    .Combine(
                        folder,
                        relativePath);

            Directory
                .CreateDirectory(
                    Path
                        .GetDirectoryName(
                            path)!);

            File
                .WriteAllText(
                    path,
                    text);
        }

        return folder;
    }

    private string DaemonOutput()
    {
        lock (_daemonOutput)
        {
            return _daemonOutput
                .ToString();
        }
    }

    private static IEnumerable<string> Lines(
        string text)
        => text
            .Split(
                '\n',
                StringSplitOptions.RemoveEmptyEntries)
            .Order(
                StringComparer.Ordinal);

    // Every file of a copy, by its path in the copy, as one text: a difference shows as the
    // first place the two texts part.
    private static string Tree(
        string folder)
        => string
            .Concat(
                Directory
                    .EnumerateFiles(
                        folder,
                        "*",
                        SearchOption.AllDirectories)
                    .Select(
                        path =>
                            Path
                                .GetRelativePath(
                                    folder,
                                    path)
                                .Replace(
                                    '\\',
                                    '/'))
                    .Where(
                        path =>
                            !path
                                .StartsWith(
                                    "obj/",
                                    StringComparison.Ordinal)
                            && !path
                                .Contains(
                                    "/obj/",
                                    StringComparison.Ordinal))
                    .Order(
                        StringComparer.Ordinal)
                    .Select(
                        path =>
                            $"== {path}\n{File.ReadAllText(Path.Combine(folder, path))}"));
}
