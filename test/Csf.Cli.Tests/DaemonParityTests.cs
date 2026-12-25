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
/// private runtime folder.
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

    // Modifiers out of order, which the modifier_order rule turns round unless a config
    // switches it off: what an .editorconfig says shows in the output.
    private const string MisindentedWithModifiersOutOfOrder
        = "namespace N;\n\npublic class B\n{\n        static public int F() => 1;\n}\n";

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
        = Directory.CreateTempSubdirectory("csf-parity-")
            .FullName;

    private string RuntimeDirectory
        => Path.Combine(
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
                    "Use.cs",
                ]);

        // csf lays the calls out over several lines, so they are compared without whitespace.
        var use
            = string.Concat(
                File.ReadAllText(
                    Path.Combine(
                        _root,
                        "in-process",
                        "Use.cs"))
                    .Where(
                        character => !char.IsWhiteSpace(character)));

        Assert.Contains(
            "Check()=>Calc.Sub(4,3)",
            use);

        Assert.Contains(
            "Probe()=>Missing.Sub(5,6)",
            use);

        Assert.Contains(
            "warning: Use.cs:7: inactive #if code calls 'Sub'",
            run.StandardError);
    }

    // Between the runs the callee's parameters are put out of order in its own file: the
    // second run must see the edit in the warm workspace, reorder them, and follow the call
    // in the other file.
    [Fact]
    public async Task A_Callee_Edited_Between_Two_Runs_Has_Its_Callers_In_Other_Files_Follow()
    {
        await AssertParityAcrossAChangeAsync(
            new Dictionary<string, string>
            {
                ["P.csproj"] = Project,
                ["Calc.cs"] = OrderedCalc,
                ["Use.cs"] = Use,
            },
            folder => Write(
                folder,
                "Calc.cs",
                Calc),
            [
                "Calc.cs",
                "Use.cs",
            ]);

        var use
            = string.Concat(
                File.ReadAllText(
                    Path.Combine(
                        _root,
                        "daemon",
                        "Use.cs"))
                    .Where(
                        character => !char.IsWhiteSpace(character)));

        Assert.Contains(
            "Calc.Sub(2,1)",
            use);

        await AssertDaemonLogCountAsync(
            1,
            "loaded (first use)");

        await AssertDaemonLogCountAsync(
            1,
            " refreshed ");
    }

    // In a project the daemon's run reads each file for its memo of clean files and hands
    // the formatter what it read: the diff is of that text, as in the client's own process.
    [Fact]
    public async Task A_Check_With_A_Diff_In_A_Project_Shows_The_Lines_Formatting_Would_Change()
    {
        var run
            = await AssertParityAsync(
                new Dictionary<string, string>
                {
                    ["P.csproj"] = Project,
                    ["First.cs"] = Misindented,
                },
                [
                    "--check",
                    "--diff",
                    "First.cs",
                ]);

        Assert.True(
            run.ExitCode == 1,
            run.ToString());

        Assert.Equal(
            "would format: First.cs\ndiff --git a/First.cs b/First.cs\n--- a/First.cs\n+++ b/First.cs\n@@ -2,5 +2,6 @@\n \n public class B\n {\n-        public int F() => 1;\n+    public int F()\n+        => 1;\n }\n1 would change\n",
            run.StandardOutput);
    }

    // `--check --diff` is a run like any other: the daemon prints the diff the client's own
    // process would, named from the client's folder.
    [Fact]
    public async Task A_Check_With_A_Diff_Prints_The_Lines_That_Would_Change()
    {
        var run
            = await AssertParityAsync(
                new Dictionary<string, string>
                {
                    ["First.cs"] = Misindented,
                    ["sub/Second.cs"] = BlockNamespace,
                },
                [
                    "--check",
                    "--diff",
                    "First.cs",
                    "sub",
                ]);

        Assert.True(
            run.ExitCode == 1,
            run.ToString());

        Assert.Contains(
            "would format: First.cs\ndiff --git a/First.cs b/First.cs\n--- a/First.cs\n+++ b/First.cs\n@@ -2,5 +2,6 @@\n \n public class B\n {\n-        public int F() => 1;\n+    public int F()\n+        => 1;\n }\n",
            run.StandardOutput,
            StringComparison.Ordinal);

        Assert.Contains(
            "would format: sub/Second.cs\ndiff --git a/sub/Second.cs b/sub/Second.cs\n",
            run.StandardOutput,
            StringComparison.Ordinal);

        Assert.EndsWith(
            "\n2 would change\n",
            run.StandardOutput,
            StringComparison.Ordinal);
    }

    // The caller the reorder would rewrite is outside the files given, so it has no
    // `would format:` line: its diff is printed all the same, from the file as it is.
    [Fact]
    public async Task A_Check_With_A_Diff_Shows_The_Caller_A_Reorder_Would_Rewrite_In_Another_File()
    {
        var run
            = await AssertParityAsync(
                new Dictionary<string, string>
                {
                    ["P.csproj"] = Project,
                    ["Calc.cs"] = Calc,
                    ["Use.cs"] = Use,
                },
                [
                    "--check",
                    "--diff",
                    "Calc.cs",
                ]);

        Assert.True(
            run.ExitCode == 1,
            run.ToString());

        Assert.Equal(
            "would rewrite caller: Use.cs\n",
            run.StandardError);

        Assert.Contains(
            "would format: Calc.cs\ndiff --git a/Calc.cs b/Calc.cs\n",
            run.StandardOutput,
            StringComparison.Ordinal);

        // The caller counts: two files would change, one of them outside the files given.
        Assert.EndsWith(
            "\n2 would change\n",
            run.StandardOutput,
            StringComparison.Ordinal);

        Assert.Contains(
            "diff --git a/Use.cs b/Use.cs\n--- a/Use.cs\n+++ b/Use.cs\n@@ -1,5 +1,5 @@\n namespace P;\n public static class Use\n {\n-    public static int Run() => Calc.Sub(1, 2);\n+    public static int Run() => Calc.Sub(2, 1);\n }\n",
            run.StandardOutput,
            StringComparison.Ordinal);

        // A check writes nothing, with a diff as without.
        Assert.Equal(
            Use,
            File.ReadAllText(
                Path.Combine(
                    _root,
                    "in-process",
                    "Use.cs")));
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
                "A.cs",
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
                "sub/G.cs",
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
                "src/App/A.cs",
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
                "Use.cs",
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
                "A.cs",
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
                "A.cs",
            ]);

    [Fact]
    public async Task A_Project_File_Changed_Between_Two_Runs_Loads_The_Session_Again()
    {
        await AssertParityAcrossAChangeAsync(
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
                "A.cs",
            ]);

        await AssertDaemonLogCountAsync(
            1,
            "loaded (first use)");

        await AssertDaemonLogCountAsync(
            1,
            "App.csproj changed)");
    }

    [Fact]
    public Task A_Project_Reads_The_Environment_Of_The_Caller()
        => AssertParityAsync(
            new Dictionary<string, string>
            {
                ["App.csproj"] = EnvironmentVersionProject,
                ["A.cs"] = BlockNamespace,
            },
            [
                "A.cs",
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
                "Lib",
            ]);

    // The lines a run prints about its files are the client's: each file as its path was
    // typed, an error with its place, and the count at the end.
    [Fact]
    public async Task A_Refused_File_And_The_Runs_Count_Are_Printed_As_In_The_Clients_Own_Process()
    {
        var run
            = await AssertParityAsync(
                new Dictionary<string, string>
                {
                    ["First.cs"] = Misindented,
                    ["sub/Broken.cs"]
                        = "public class Broken\n{\n    public int F() => 1 + ;\n}\n",
                },
                [
                    "First.cs",
                    "sub",
                ]);

        Assert.Equal(
            (2,
             "formatted: First.cs\n1 changed, 1 refused\n",
             "error: sub/Broken.cs:3:27: parse error: CS1525: Invalid expression term ';'\n"),
            (run.ExitCode,
             run.StandardOutput,
             run.StandardError));
    }

    // A file csf refuses gets the parameter reorder, and nothing else, when that reorder
    // rewrote a call of it in another file: declaration and call stay in step, through the
    // daemon as in the client's own process. The refusal is a real one, a comment between
    // two modifiers that the modifier rewrite would drop; when csf learns to place it, this
    // test needs another refusal.
    [Fact]
    public async Task A_Refused_File_The_Reorder_Changed_Gets_The_Reorder_As_In_The_Clients_Own_Process()
    {
        var run
            = await AssertParityAsync(
                new Dictionary<string, string>
                {
                    ["P.csproj"] = Project,
                    ["Calc.cs"]
                        = "namespace P;\npublic static class Calc\n{\n    static /* keep */ public int Sub(int b, int a) => a - b;\n}\n",
                    ["Use.cs"] = Use,
                },
                [
                    "Calc.cs",
                    "Use.cs",
                ]);

        Assert.Equal(
            (2,
             "formatted: Use.cs\n1 changed, 1 refused\n",
             "error: Calc.cs:4: csf cannot place the comment \"/* keep */\" (ModifierOrderRewriter would drop it); wrote the parameter reorder only, the file could not be formatted\n"),
            (run.ExitCode,
             run.StandardOutput,
             run.StandardError));

        // The parameters are in csf's order, the modifiers and the layout as written.
        Assert.Equal(
            "namespace P;\npublic static class Calc\n{\n    static /* keep */ public int Sub(int a, int b) => a - b;\n}\n",
            File.ReadAllText(
                Path.Combine(
                    _root,
                    "in-process",
                    "Calc.cs")));
    }

    // Nothing is written by --check and nothing changes between the runs, so the second run
    // takes the loaded workspace as it is, and the pre-pass result the first run made over it.
    [Fact]
    public async Task A_Second_Check_Run_Reuses_The_Workspace_And_The_Pre_Pass()
    {
        await AssertParityAcrossAChangeAsync(
            new Dictionary<string, string>
            {
                ["P.csproj"] = Project,
                ["Calc.cs"] = Calc,
                ["Use.cs"] = Use,
                ["B.cs"] = Misindented,
            },
            _ =>
            {
            },
            [
                "--check",
                "Calc.cs",
                "Use.cs",
                "B.cs",
            ]);

        await AssertDaemonLogCountAsync(
            1,
            "loaded (first use)");

        await AssertDaemonLogCountAsync(
            1,
            " reused ");

        await AssertDaemonLogCountAsync(
            1,
            "pre-pass reused");
    }

    // The first run writes the files it formats; the second finds them changed, parses them
    // again into the loaded workspace, and has nothing left to do, as in-process has not.
    [Fact]
    public async Task A_Second_Format_Run_Refreshes_The_Files_The_First_Wrote()
    {
        await AssertParityAcrossAChangeAsync(
            new Dictionary<string, string>
            {
                ["P.csproj"] = Project,
                ["Calc.cs"] = Calc,
                ["Use.cs"] = Use,
                ["B.cs"] = Misindented,
            },
            _ =>
            {
            },
            [
                "Calc.cs",
                "Use.cs",
                "B.cs",
            ]);

        await AssertDaemonLogCountAsync(
            1,
            "loaded (first use)");

        await AssertDaemonLogCountAsync(
            1,
            " refreshed ");
    }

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
                "src/App/A.cs",
            ]);

    // A caller added in a new file between the runs is outside the scope, so only a workspace
    // that knows the file rewrites its call; the warm workspace must load again to know it.
    [Fact]
    public async Task A_Source_File_Added_Between_Two_Runs_Is_Loaded()
    {
        await AssertParityAcrossAChangeAsync(
            new Dictionary<string, string>
            {
                ["P.csproj"] = Project,
                ["Calc.cs"] = Calc,
            },
            folder =>
            {
                Write(
                    folder,
                    "Calc.cs",
                    Calc);

                Write(
                    folder,
                    "Use.cs",
                    Use);
            },
            [
                "Calc.cs",
            ]);

        Assert.True(
            File.ReadAllText(
                Path.Combine(
                    _root,
                    "daemon",
                    "Use.cs"))
                .Contains(
                    "Sub(2, 1)",
                    StringComparison.Ordinal),
            "the caller added between the runs was not rewritten");

        await AssertDaemonLogCountAsync(
            1,
            "loaded (a file was added or removed)");
    }

    // The caller's file goes between the runs: a workspace that still held it would rewrite a
    // file that is not there.
    [Fact]
    public async Task A_Source_File_Removed_Between_Two_Runs_Is_Loaded()
    {
        await AssertParityAcrossAChangeAsync(
            new Dictionary<string, string>
            {
                ["P.csproj"] = Project,
                ["Calc.cs"] = Calc,
                ["Use.cs"] = Use,
            },
            folder =>
            {
                File.Delete(
                    Path.Combine(
                        folder,
                        "Use.cs"));

                Write(
                    folder,
                    "Calc.cs",
                    Calc);
            },
            [
                "Calc.cs",
            ]);

        await AssertDaemonLogCountAsync(
            1,
            "loaded (a file was added or removed)");
    }

    [Fact]
    public Task A_Sub_Folder_Editorconfig_Applies_To_Its_Files()
        => AssertParityAsync(
            new Dictionary<string, string>
            {
                ["App.csproj"] = Project,
                [".editorconfig"]
                    = "root = true\n\n[*.cs]\ncsf_rule_modifier_order = true\n",
                ["sub/.editorconfig"]
                    = "[*.cs]\ncsf_rule_modifier_order = false\n",
                ["sub/B.cs"] = MisindentedWithModifiersOutOfOrder,
            },
            [
                "sub/B.cs",
            ]);

    // The config is read by every run, so the output follows either way; the session loads
    // again too, as the planner reads .editorconfig files for the files it may rewrite.
    [Fact]
    public async Task A_Sub_Folder_Editorconfig_Changed_Between_Two_Runs_Is_Read_Again()
    {
        await AssertParityAcrossAChangeAsync(
            new Dictionary<string, string>
            {
                ["App.csproj"] = Project,
                [".editorconfig"]
                    = "root = true\n\n[*.cs]\ncsf_rule_modifier_order = true\n",
                ["sub/.editorconfig"]
                    = "[*.cs]\ncsf_rule_modifier_order = false\n",
                ["sub/B.cs"] = MisindentedWithModifiersOutOfOrder,
            },
            folder =>
            {
                Write(
                    folder,
                    "sub/.editorconfig",
                    "[*.cs]\ncsf_rule_modifier_order = true\n");

                Write(
                    folder,
                    "sub/B.cs",
                    MisindentedWithModifiersOutOfOrder);
            },
            [
                "sub/B.cs",
            ]);

        await AssertDaemonLogCountAsync(
            1,
            ".editorconfig changed)");
    }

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
                "Holder.cs",
            ]);

    [Fact]
    public Task An_Editorconfig_Added_Above_The_Root_Between_Two_Runs_Is_Read()
        => AssertParityAcrossAChangeAsync(
            new Dictionary<string, string>
            {
                ["App.csproj"] = Project,
                ["B.cs"] = MisindentedWithModifiersOutOfOrder,
            },
            folder =>
            {
                Write(
                    Path.GetDirectoryName(folder)!,
                    ".editorconfig",
                    "[*.cs]\ncsf_rule_modifier_order = false\n");

                Write(
                    folder,
                    "B.cs",
                    MisindentedWithModifiersOutOfOrder);
            },
            [
                "B.cs",
            ]);

    [Fact]
    public Task An_Editorconfig_Changed_Between_Two_Runs_Is_Read_Again()
        => AssertParityAcrossAChangeAsync(
            new Dictionary<string, string>
            {
                ["App.csproj"] = Project,
                [".editorconfig"]
                    = "root = true\n\n[*.cs]\ncsf_rule_modifier_order = true\n",
                ["B.cs"] = MisindentedWithModifiersOutOfOrder,
            },
            folder =>
            {
                Write(
                    folder,
                    ".editorconfig",
                    "root = true\n\n[*.cs]\ncsf_rule_modifier_order = false\n");

                Write(
                    folder,
                    "B.cs",
                    MisindentedWithModifiersOutOfOrder);
            },
            [
                "B.cs",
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
                "B.cs",
            ]);

    public async Task DisposeAsync()
    {
        try
        {
            await CsfProcess.RunAsync(
                _root,
                [
                    "daemon",
                    "--stop",
                ],
                RuntimeDirectory);
        }
        catch (TimeoutException)
        {
            // The daemon is killed below.
        }

        if (_daemon is
            {
                HasExited: false,
            })
        {
            _daemon.Kill(entireProcessTree: true);

            await _daemon.WaitForExitAsync();
        }

        _daemon?.Dispose();

        Directory.Delete(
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
            folder => Write(
                folder,
                "A.cs",
                BlockNamespace),
            [
                "A.cs",
            ],
            new Dictionary<string, string>
            {
                ["PARITY_LANG_VERSION"] = "7.3",
            },
            new Dictionary<string, string>
            {
                ["PARITY_LANG_VERSION"] = "latest",
            });

    public async Task InitializeAsync()
    {
        Directory.CreateDirectory(RuntimeDirectory);

        var startInfo
            = CsfProcess.StartInfo(
                _root,
                [
                    "daemon",
                ],
                RuntimeDirectory);

        _daemon
            = Process.Start(startInfo)
            ?? throw new InvalidOperationException("csf daemon did not start");

        // Drained as it comes: a daemon blocked on a full pipe would stop answering.
        _daemon.OutputDataReceived
            += (_,
                line) => Append(line.Data);

        _daemon.ErrorDataReceived
            += (_,
                line) => Append(line.Data);

        _daemon.BeginOutputReadLine();

        _daemon.BeginErrorReadLine();

        var socketPath
            = Path.Combine(
                RuntimeDirectory,
                "csf",
                "global.sock");

        var deadline
            = DateTime.UtcNow
                .AddSeconds(30);

        while (!File.Exists(socketPath))
        {
            if (_daemon.HasExited
                || DateTime.UtcNow > deadline)
            {
                throw new InvalidOperationException(
                    $"csf daemon did not open {socketPath}: {DaemonOutput()}");
            }

            await Task.Delay(50);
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
            _daemonOutput.AppendLine(line);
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
                "A.cs",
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

    // Two runs over different parts of one solution share its session: the first reorders in
    // Lib and rewrites App's call, the second formats App.
    [Fact]
    public async Task Two_Scopes_Of_One_Solution_Share_A_Session_And_Format_As_In_Process()
    {
        await AssertParityAcrossAChangeAsync(
            new Dictionary<string, string>
            {
                ["All.slnx"]
                    = "<Solution>\n  <Project Path=\"Lib/Lib.csproj\" />\n  <Project Path=\"App/App.csproj\" />\n</Solution>\n",
                ["Lib/Lib.csproj"] = Project,
                ["Lib/Calc.cs"] = Calc,
                ["App/App.csproj"] = ProjectReferencingLib,
                ["App/Use.cs"]
                    = "namespace App;\npublic static class Use\n{\n    public static int Run() => P.Calc.Sub(1, 2);\n}\n",
            },
            _ =>
            {
            },
            [
                "Lib",
            ],
            argumentsAfter: [
                "App",
            ]);

        await AssertDaemonLogCountAsync(
            1,
            "All.slnx loaded (first use)");

        await AssertDaemonLogCountAsync(
            1,
            "All.slnx refreshed ");
    }

    // Formats both copies, changes each the same way, and formats them again: the in-process
    // copy with a csf process for each run, the other through the one daemon for both. So a
    // daemon that keeps anything it read in the first run past the change fails here.
    private async Task AssertParityAcrossAChangeAsync(
        IReadOnlyDictionary<string, string> layout,
        Action<string> change,
        IReadOnlyList<string> arguments,
        IReadOnlyDictionary<string, string>? environmentBefore = null,
        IReadOnlyDictionary<string, string>? environmentAfter = null,
        IReadOnlyList<string>? argumentsAfter = null)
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

        change(inProcessCopy);

        change(daemonCopy);

        await AssertSameRunAsync(
            inProcessCopy,
            daemonCopy,
            argumentsAfter ?? arguments,
            environmentAfter ?? environmentBefore,
            "the run after the change");
    }

    private string WriteLayout(
        string copy,
        IReadOnlyDictionary<string, string> layout)
    {
        var folder
            = Path.Combine(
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
            = Path.Combine(
                folder,
                relativePath);

        Directory.CreateDirectory(
            Path.GetDirectoryName(path)!);

        File.WriteAllText(
            path,
            text);
    }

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
            = await CsfProcess.RunAsync(
                inProcessCopy,
                [
                    "--no-daemon",
                    ..arguments,
                ],
                RuntimeDirectory,
                environment);

        var throughDaemon
            = await CsfProcess.RunAsync(
                daemonCopy,
                arguments,
                RuntimeDirectory,
                environment);

        var context
            = $"{run}, in-process:\n{inProcess}\nthrough the daemon:\n{throughDaemon}\ndaemon log:\n{DaemonOutput()}";

        Assert.True(
            inProcess.ExitCode == throughDaemon.ExitCode,
            $"exit codes differ\n{context}");

        // csf formats files in parallel and reports each as it finishes, so only the order of
        // the lines within a stream may differ between two runs.
        Assert.True(
            Lines(inProcess.StandardOutput)
                .SequenceEqual(
                    Lines(throughDaemon.StandardOutput)),
            $"stdout differs\n{context}");

        Assert.True(
            Lines(inProcess.StandardError)
                .SequenceEqual(
                    Lines(throughDaemon.StandardError)),
            $"stderr differs\n{context}");

        Assert.True(
            Tree(inProcessCopy)
                == Tree(daemonCopy),
            $"the files differ after {run}\nin-process:\n{Tree(inProcessCopy)}\nthrough the daemon:\n{Tree(daemonCopy)}");

        return inProcess;
    }

    private static IEnumerable<string> Lines(
        string text)
        => text
            .Split(
                '\n',
                StringSplitOptions.RemoveEmptyEntries)
            .Order(StringComparer.Ordinal);

    // Every file of a copy, by its path in the copy, as one text: a difference shows as the
    // first place the two texts part.
    private static string Tree(
        string folder)
        => string.Concat(
            Directory.EnumerateFiles(
                folder,
                "*",
                SearchOption.AllDirectories)
                .Select(
                    path => Path.GetRelativePath(
                        folder,
                        path)
                        .Replace(
                            '\\',
                            '/'))
                .Where(
                    path => !path.StartsWith(
                        "obj/",
                        StringComparison.Ordinal)
                        && !path.Contains(
                            "/obj/",
                            StringComparison.Ordinal))
                .Order(StringComparer.Ordinal)
                .Select(
                    path => $"== {path}\n{File.ReadAllText(Path.Combine(folder, path))}"));

    // The daemon says on its own stderr what each run got from its workspace session
    // (loaded, refreshed, reused) and when it reused a pre-pass result; the lines are drained
    // as they come, so a line a run made may land a moment after the run's exit.
    private async Task AssertDaemonLogCountAsync(
        int count,
        string text)
    {
        var deadline
            = DateTime.UtcNow
                .AddSeconds(5);

        while (DaemonLogCount(text)
            < count
            && DateTime.UtcNow < deadline)
        {
            await Task.Delay(50);
        }

        Assert.True(
            DaemonLogCount(text)
                == count,
            $"expected {count} daemon log line(s) with '{text}'\ndaemon log:\n{DaemonOutput()}");
    }

    private int DaemonLogCount(
        string text)
        => DaemonOutput()
            .Split('\n')
            .Count(
                line => line.Contains(
                    text,
                    StringComparison.Ordinal));

    private string DaemonOutput()
    {
        lock (_daemonOutput)
        {
            return _daemonOutput.ToString();
        }
    }
}
