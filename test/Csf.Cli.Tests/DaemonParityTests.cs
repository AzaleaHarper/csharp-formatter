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

    // Sets every project below it to C# 7.3.
    private const string Csharp73Props
        = "<Project>\n  <PropertyGroup>\n    <LangVersion>7.3</LangVersion>\n  </PropertyGroup>\n</Project>\n";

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

    private const string Gate
        = "namespace P;\npublic static class Gate\n{\n    public static int Open() => 1;\n}\n";

    // _gate runs code; _beta runs none; whether _alpha does depends on Widget, which another
    // file declares: null! into a class runs none, into a struct it calls Widget's operator.
    private const string Holder
        = "namespace P;\npublic class Holder\n{\n    private readonly int _gate = Gate.Open();\n    private System.Type _beta = typeof(Holder);\n    private Widget _alpha = null!;\n}\n";

    // Calls Calc.Sub from code only EXTRAS compiles, once through a type that does not exist.
    private const string InactiveUse
        = "namespace P;\npublic static class Use\n{\n    public static int Run() => Calc.Sub(1, 2);\n#if EXTRAS\n    public static int Check() => Calc.Sub(3, 4);\n    public static int Probe() => Missing.Sub(5, 6);\n#endif\n}\n";

    private const string Misindented
        = "namespace N;\n\npublic class B\n{\n        public int F() => 1;\n}\n";

    private const string OrderedCalc
        = "namespace P;\npublic static class Calc\n{\n    public static int Sub(int a, int b) => a - b;\n}\n";

    private const string Project
        = """
        <Project Sdk="Microsoft.NET.Sdk">
          <PropertyGroup>
            <TargetFramework>net11.0</TargetFramework>
          </PropertyGroup>
        </Project>
        """;

    private const string ProjectReferencingLib
        = """
        <Project Sdk="Microsoft.NET.Sdk">
          <PropertyGroup>
            <TargetFramework>net11.0</TargetFramework>
          </PropertyGroup>
          <ItemGroup>
            <ProjectReference Include="../Lib/Lib.csproj" />
          </ItemGroup>
        </Project>
        """;

    private const string Use
        = "namespace P;\npublic static class Use\n{\n    public static int Run() => Calc.Sub(1, 2);\n}\n";

    private const string WidgetClass
        = "namespace P;\npublic class Widget\n{\n}\n";

    private const string WidgetStruct
        = "namespace P;\npublic struct Widget\n{\n    public static implicit operator Widget(string text) => default;\n}\n";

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
    public async Task A_Call_In_An_Inactive_Branch_Is_Rewritten_And_One_That_Binds_Nowhere_Reported()
    {
        var run
            = await AssertParityAsync(
                new Dictionary<string, string>
                {
                    ["P.csproj"] = Project,
                    ["Calc.cs"] = Calc,
                    ["Use.cs"] = InactiveUse,
                },
                [
                    "Calc.cs",
                    "Use.cs"
                ]);

        // csf lays the calls out over several lines, so they are compared without whitespace.
        var use
            = string
                .Concat(
                    File
                        .ReadAllText(
                            Path
                                .Combine(
                                    _root,
                                    "in-process",
                                    "Use.cs"))
                        .Where(
                            character =>
                                !char
                                    .IsWhiteSpace(
                                        character)));

        Assert
            .Contains(
                "Check()=>Calc.Sub(4,3)",
                use);

        Assert
            .Contains(
                "Probe()=>Missing.Sub(5,6)",
                use);

        Assert
            .Contains(
                "warning: <copy>/Use.cs:7: inactive #if code calls 'Sub'",
                run.StandardError);
    }

    [Fact]
    public Task A_Directory_Build_Props_Added_Between_Two_Runs_Is_Read()
        => AssertParityAcrossAChangeAsync(
            new Dictionary<string, string>
            {
                ["App.csproj"] = Project,
                ["A.cs"] = BlockNamespace,
            },
            folder =>
                {
                    Write(
                        folder,
                        "Directory.Build.props",
                        Csharp73Props);

                    Write(
                        folder,
                        "A.cs",
                        BlockNamespace);
                },
            [
                "A.cs"
            ]);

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
    public Task A_Project_File_Changed_Between_Two_Runs_Is_Read_Again()
        => AssertParityAcrossAChangeAsync(
            new Dictionary<string, string>
            {
                ["App.csproj"] = Csharp73Project,
                ["A.cs"] = BlockNamespace,
            },
            folder =>
                {
                    Write(
                        folder,
                        "App.csproj",
                        Project);

                    Write(
                        folder,
                        "A.cs",
                        BlockNamespace);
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

    // The solution lists Lib alone, so App is found by the scan of the repository for the
    // projects that reference Lib. Between the runs App comes to reference Lib and to call
    // Calc.Sub, whose parameters the second run reorders: App's call must be rewritten too.
    [Fact]
    public Task A_Project_Reference_Added_Between_Two_Runs_Brings_Its_Callers_In()
        => AssertParityAcrossAChangeAsync(
            new Dictionary<string, string>
            {
                ["All.slnx"]
                    = "<Solution>\n  <Project Path=\"Lib/Lib.csproj\" />\n</Solution>\n",
                ["Lib/Lib.csproj"] = Project,
                ["Lib/Calc.cs"] = OrderedCalc,
                ["App/App.csproj"] = Project,
                ["App/Use.cs"]
                    = "namespace App;\npublic static class Use\n{\n    public static int Run() => 1;\n}\n",
            },
            folder =>
                {
                    Write(
                        folder,
                        "App/App.csproj",
                        ProjectReferencingLib);

                    Write(
                        folder,
                        "App/Use.cs",
                        "namespace App;\npublic static class Use\n{\n    public static int Run() => P.Calc.Sub(1, 2);\n}\n");

                    Write(
                        folder,
                        "Lib/Calc.cs",
                        Calc);
                },
            [
                "Lib"
            ]);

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
    public Task A_Type_Changed_In_Another_File_Between_Two_Runs_Is_Read_Again()
        => AssertParityAcrossAChangeAsync(
            new Dictionary<string, string>
            {
                ["P.csproj"] = Project,
                ["Gate.cs"] = Gate,
                ["Widget.cs"] = WidgetClass,
                ["Holder.cs"] = Holder,
            },
            folder =>
                {
                    Write(
                        folder,
                        "Widget.cs",
                        WidgetStruct);

                    Write(
                        folder,
                        "Holder.cs",
                        Holder);
                },
            [
                "Holder.cs"
            ]);

    [Fact]
    public Task An_Editorconfig_Added_Above_The_Root_Between_Two_Runs_Is_Read()
        => AssertParityAcrossAChangeAsync(
            new Dictionary<string, string>
            {
                ["App.csproj"] = Project,
                ["B.cs"] = Misindented,
            },
            folder =>
                {
                    Write(
                        Path
                            .GetDirectoryName(
                                folder)!,
                        ".editorconfig",
                        "[*.cs]\nindent_size = 2\n");

                    Write(
                        folder,
                        "B.cs",
                        Misindented);
                },
            [
                "B.cs"
            ]);

    [Fact]
    public Task An_Editorconfig_Changed_Between_Two_Runs_Is_Read_Again()
        => AssertParityAcrossAChangeAsync(
            new Dictionary<string, string>
            {
                ["App.csproj"] = Project,
                [".editorconfig"] = "root = true\n\n[*.cs]\nindent_size = 4\n",
                ["B.cs"] = Misindented,
            },
            folder =>
                {
                    Write(
                        folder,
                        ".editorconfig",
                        "root = true\n\n[*.cs]\nindent_size = 2\n");

                    Write(
                        folder,
                        "B.cs",
                        Misindented);
                },
            [
                "B.cs"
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

    [Fact]
    public Task Each_Run_Reads_The_Environment_Of_Its_Caller()
        => AssertParityAcrossAChangeAsync(
            new Dictionary<string, string>
            {
                ["App.csproj"] = EnvironmentVersionProject,
                ["A.cs"] = BlockNamespace,
            },
            folder => Write(folder, "A.cs", BlockNamespace),
            [
                "A.cs"
            ],
            new Dictionary<string, string>
            {
                ["PARITY_LANG_VERSION"] = "7.3",
            },
            new Dictionary<string, string>
            {
                ["PARITY_LANG_VERSION"] = "latest",
            });

    // Formats both copies, changes each the same way, and formats them again: the in-process
    // copy with a csf process for each run, the other through the one daemon for both. So a
    // daemon that keeps anything it read in the first run past the change fails here.
    private async Task AssertParityAcrossAChangeAsync(
        IReadOnlyDictionary<string, string> layout,
        Action<string> change,
        IReadOnlyList<string> arguments,
        IReadOnlyDictionary<string, string>? environmentBefore = null,
        IReadOnlyDictionary<string, string>? environmentAfter = null)
    {
        var inProcessCopy
            = WriteLayout(
                "in-process",
                layout);

        var daemonCopy
            = WriteLayout(
                "daemon",
                layout);

        await AssertSameRunAsync(
            inProcessCopy,
            daemonCopy,
            arguments,
            environmentBefore,
            "the run before the change");

        change(
            inProcessCopy);

        change(
            daemonCopy);

        await AssertSameRunAsync(
            inProcessCopy,
            daemonCopy,
            arguments,
            environmentAfter ?? environmentBefore,
            "the run after the change");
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
    // Returns the in-process run, which the daemon's matched.
    private async Task<CsfRun> AssertParityAsync(
        IReadOnlyDictionary<string, string> layout,
        IReadOnlyList<string> arguments,
        IReadOnlyDictionary<string, string>? environment = null)
        => await AssertSameRunAsync(
            WriteLayout(
                "in-process",
                layout),
            WriteLayout(
                "daemon",
                layout),
            arguments,
            environment,
            "the run");

    // Runs csf in each copy, in-process and through the daemon, then compares the exit codes,
    // both streams and every file.
    private async Task<CsfRun> AssertSameRunAsync(
        string inProcessCopy,
        string daemonCopy,
        IReadOnlyList<string> arguments,
        IReadOnlyDictionary<string, string>? environment,
        string run)
    {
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
            = $"{run}, in-process:\n{inProcess}\nthrough the daemon:\n{throughDaemon}\ndaemon log:\n{DaemonOutput()}";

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
            .True(
                Tree(inProcessCopy) == Tree(daemonCopy),
                $"the files differ after {run}\nin-process:\n{Tree(inProcessCopy)}\nthrough the daemon:\n{Tree(daemonCopy)}");

        return inProcess;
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
            Write(
                folder,
                relativePath,
                text);
        }

        return folder;
    }

    private static void Write(
        string folder,
        string relativePath,
        string text)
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
}
