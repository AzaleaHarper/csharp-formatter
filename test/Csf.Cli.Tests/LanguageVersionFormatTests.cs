using Csf.Workspace;
using Xunit;

namespace Csf.Cli.Tests;

/// <summary>
/// csf reads a project's code at the project's own C# language version, as the compiler builds it.
/// Roslyn's default is its newest version, under which older code means something else: from C# 14,
/// <c>field</c> in an accessor is the property's backing field, so in a C# 13 project a class's
/// field named <c>field</c> looked unused, and a cast or a <c>!</c> it needs looked redundant. The
/// projects below target net9.0, which compiles at C# 13; each line the tests keep breaks that
/// build when it is removed. Some also target net11.0, which compiles at C# 15, and have a second
/// file: a compilation of one tree takes the version of a tree swapped into it, while Roslyn
/// refuses a compilation whose trees were parsed at different versions.
/// </summary>
[Collection("ActiveWorkspace")]
public sealed class LanguageVersionFormatTests
{
    private const string Net9AndNet11Project
        = """
        <Project Sdk="Microsoft.NET.Sdk">
          <PropertyGroup>
            <TargetFrameworks>net9.0;net11.0</TargetFrameworks>
            <Nullable>enable</Nullable>
          </PropertyGroup>
        </Project>
        """;

    private const string Net9Project
        = """
        <Project Sdk="Microsoft.NET.Sdk">
          <PropertyGroup>
            <TargetFramework>net9.0</TargetFramework>
            <Nullable>enable</Nullable>
          </PropertyGroup>
        </Project>
        """;

    private const string OtherFile
        = "namespace N; public class Other { public int Size() => 1; }";

    [Fact]
    public async Task A_Branch_Only_A_Newer_Framework_Compiles_Is_Formatted()
    {
        // A branch pass turns on the NET10_0_OR_GREATER branch, a C# 14 extension block the net9.0
        // build never compiles. Branch passes bind nothing, so they read the file at Roslyn's
        // newest version, and the block is formatted like the rest of the file.
        var formatResult
            = await FormatResultInProjectAsync(
                commit: false,
                projectXml: Net9Project,
                source: "namespace N\n{\n    public static class Numbers\n    {\n        public static int Thrice(this int i) => i * 3;\n#if NET10_0_OR_GREATER\n        extension(int i) { public int Twice => i * 2; }\n#endif\n    }\n}\n",
                targets: [
                    "net9.0"
                ]);

        Assert
            .Empty(
                formatResult.Warnings);

        Assert
            .Contains(
                "public int Twice\n",
                formatResult
                    .FormattedText!
                    .ReplaceLineEndings(
                        "\n"));
    }

    [Fact]
    public async Task A_Branch_The_Projects_Version_Cannot_Parse_Is_Still_Formatted()
    {
        // The net9.0 build defines NET9_0 and never compiles the #else branch, a C# 14 extension
        // block. csf's default pass defines no symbols and reads that branch, which does not parse
        // below C# 14, so csf parses this file at Roslyn's newest version, and its semantic rules
        // leave it alone.
        var formatted
            = await FormatInProjectAsync(
                commit: false,
                projectXml: Net9Project,
                source: "namespace N\n{\n    public static class Numbers\n    {\n#if NET9_0\n        public static int Twice(this int i) => i * 2;\n#else\n        extension(int i)\n        {\n            public int Twice => i * 2;\n        }\n#endif\n    }\n}\n",
                targets: [
                    "net9.0"
                ]);

        Assert
            .Contains(
                "extension(",
                formatted);
    }

    [Fact]
    public async Task A_Cast_Is_Kept_After_An_Earlier_Rule_Has_Rewritten_The_File()
    {
        // concat_to_interpolation rewrites Greet before redundant_cast runs, so the cast rule binds
        // the rewritten tree, not the one csf parsed.
        var formatted
            = await FormatInProjectAsync(
                commit: false,
                projectXml: Net9Project,
                source: """namespace N; public class Holder { private long field = 7; public int Narrow { get => (int)field; } public long Raw() => field; public string Greet(string name) => "Hello " + name; }""",
                targets: [
                    "net9.0"
                ]);

        Assert
            .Contains(
                "$\"Hello {name}\"",
                formatted);

        Assert
            .Contains(
                "(int)field",
                formatted);
    }

    [Fact]
    public async Task A_Cast_Is_Kept_In_A_File_The_Projects_Version_Cannot_Parse()
    {
        // The #else branch is a C# 14 extension block the net9.0 build turns off and csf's default
        // pass reads, so csf parses this file at Roslyn's newest version, where `field` in the
        // accessor is the property's int backing field and the cast looked redundant. The C# 13
        // build casts the class's long field and fails with CS0266 without it.
        var formatted
            = await FormatInProjectAsync(
                commit: false,
                otherSource: OtherFile,
                projectXml: Net9Project,
                source: "namespace N\n{\n    public class Holder\n    {\n        private long field = 7;\n        public int Narrow { get => (int)field; }\n        public long Raw() => field;\n    }\n\n    public static class Numbers\n    {\n#if NET9_0\n        public static int Twice(this int i) => i * 2;\n#else\n        extension(int i)\n        {\n            public int Twice => i * 2;\n        }\n#endif\n    }\n}\n",
                targets: [
                    "net9.0"
                ]);

        Assert
            .Contains(
                "(int)field",
                formatted);
    }

    [Fact]
    public async Task A_Cast_Is_Kept_When_A_Todo_Marker_Is_Tagged()
    {
        // Tagging the marker rewrites the file before the semantic rules bind it, and the tagged
        // file must still bind in its project, at its version.
        var formatted
            = await FormatInProjectAsync(
                commit: true,
                projectXml: Net9Project,
                source: "namespace N;\npublic class Holder\n{\n    // TODO: tidy\n    private long field = 7;\n    public int Narrow { get => (int)field; }\n    public long Raw() => field;\n}\n",
                targets: [
                    "net9.0"
                ]);

        Assert
            .Contains(
                "TODO(@",
                formatted);

        Assert
            .Contains(
                "(int)field",
                formatted);
    }

    [Fact]
    public async Task A_Cast_Only_The_Older_Version_Needs_Is_Kept()
    {
        // net9.0 compiles at C# 13, where `field` is the class's long field and the cast narrows it;
        // net11.0 compiles at C# 15, where `field` is the property's int backing field and the cast
        // is redundant. Without it the net9.0 build fails with CS0266.
        var formatted
            = await FormatInProjectAsync(
                commit: false,
                otherSource: OtherFile,
                projectXml: Net9AndNet11Project,
                source: "namespace N; public class Holder { private long field = 7; public int Narrow { get => (int)field; } public long Raw() => field; }",
                targets: [
                    "net9.0",
                    "net11.0"
                ]);

        Assert
            .Contains(
                "(int)field",
                formatted);
    }

    [Fact]
    public async Task A_Cast_Redundant_Under_Both_Versions_Is_Removed()
    {
        // `count` is an int at C# 13 and at C# 15: each framework, reading the file at its own
        // version, finds the cast redundant.
        var formatted
            = await FormatInProjectAsync(
                commit: false,
                otherSource: OtherFile,
                projectXml: Net9AndNet11Project,
                source: "namespace N; public class Holder { private int count = 7; public int Twice() => (int)count * 2; }",
                targets: [
                    "net9.0",
                    "net11.0"
                ]);

        Assert
            .DoesNotContain(
                "(int)count",
                formatted);
    }

    [Fact]
    public async Task A_Cast_The_Project_Needs_Is_Kept()
    {
        // At C# 13 `field` is the class's long field; at C# 14 it is the property's int backing
        // field, and the cast looked redundant. Without it the C# 13 build fails with CS0266.
        var formatted
            = await FormatInProjectAsync(
                commit: false,
                projectXml: Net9Project,
                source: "namespace N; public class Holder { private long field = 7; public int Narrow { get => (int)field; } public long Raw() => field; }",
                targets: [
                    "net9.0"
                ]);

        Assert
            .Contains(
                "(int)field",
                formatted);
    }

    [Fact]
    public async Task A_Field_Named_Field_Is_Kept()
    {
        // At C# 14 the getter reads the backing field, so the class's field looked unused; without
        // it the C# 13 build fails with CS0103.
        var formatted
            = await FormatInProjectAsync(
                commit: false,
                projectXml: Net9Project,
                source: "namespace N; public class Holder { private int field = 42; public int P { get => field; } }",
                targets: [
                    "net9.0"
                ]);

        Assert
            .Contains(
                "private int field",
                formatted);
    }

    [Fact]
    public async Task A_Field_Named_Field_Is_Kept_After_An_Unused_Member_Goes()
    {
        // unused_private_member removes Unused, then binds the reduced file again to look for
        // members that only Unused used; that second look must read the file at C# 13 too.
        var formatted
            = await FormatInProjectAsync(
                commit: false,
                projectXml: Net9Project,
                source: "namespace N; public class Holder { private int field = 42; public int P { get => field; } private void Unused() { } }",
                targets: [
                    "net9.0"
                ]);

        Assert
            .DoesNotContain(
                "Unused",
                formatted);

        Assert
            .Contains(
                "private int field",
                formatted);
    }

    [Fact]
    public async Task A_Null_Forgiving_Operator_Only_The_Older_Version_Needs_Is_Kept()
    {
        // At C# 13 (net9.0) `field` is the class's string? field, which the string getter returns
        // without a warning only with `!`: without it the net9.0 build warns CS8603. At C# 15
        // (net11.0) `field` is the property's backing field, which the constructor sets through P,
        // and the `!` looked redundant.
        var formatted
            = await FormatInProjectAsync(
                commit: false,
                otherSource: OtherFile,
                projectXml: Net9AndNet11Project,
                source: "namespace N; public class Holder { private string? field; public Holder(string start) { P = start; } public string P { get => field!; set => field = value; } public string? Raw() => field; }",
                targets: [
                    "net9.0",
                    "net11.0"
                ]);

        Assert
            .Contains(
                "field!",
                formatted);
    }

    [Fact]
    public async Task A_Null_Forgiving_Operator_Redundant_Under_Both_Versions_Is_Removed()
    {
        // `text` is a string parameter that is never null, at C# 13 and at C# 15.
        var formatted
            = await FormatInProjectAsync(
                commit: false,
                otherSource: OtherFile,
                projectXml: Net9AndNet11Project,
                source: "namespace N; public class Holder { public int Length(string text) => text!.Length; }",
                targets: [
                    "net9.0",
                    "net11.0"
                ]);

        Assert
            .DoesNotContain(
                "text!",
                formatted);
    }

    [Fact]
    public async Task A_Null_Forgiving_Operator_The_Project_Needs_Is_Kept()
    {
        // At C# 13 `field` is the class's string? field, which the string getter returns without a
        // warning only with `!`: without it the C# 13 build warns CS8603. At C# 14 `field` is the
        // property's backing field, which the constructor sets through P, and the `!` looked
        // redundant.
        var formatted
            = await FormatInProjectAsync(
                commit: false,
                projectXml: Net9Project,
                source: "namespace N; public class Holder { private string? field; public Holder(string start) { P = start; } public string P { get => field!; set => field = value; } public string? Raw() => field; }",
                targets: [
                    "net9.0"
                ]);

        Assert
            .Contains(
                "field!",
                formatted);
    }

    [Fact]
    public async Task A_Project_That_Also_Targets_NetStandard_Keeps_Its_Block_Namespace()
    {
        // netstandard2.0 compiles at C# 7.3, so a file-scoped namespace (C# 10) fails that target's
        // build with CS8370, whatever net11.0 allows.
        var formatted
            = await FormatInProjectAsync(
                commit: false,
                projectXml: """
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup>
                    <TargetFrameworks>netstandard2.0;net11.0</TargetFrameworks>
                  </PropertyGroup>
                </Project>
                """,
                source: "namespace N\n{\n    public class Greeter\n    {\n        public int Size() => 1;\n    }\n}\n",
                targets: [
                    "netstandard2.0",
                    "net11.0"
                ]);

        Assert
            .DoesNotContain(
                "namespace N;",
                formatted);

        Assert
            .Contains(
                "namespace N\n{",
                formatted
                    .ReplaceLineEndings(
                        "\n"));
    }

    [Fact]
    public async Task A_Using_Neither_Version_Needs_Is_Removed()
    {
        var formatted
            = await FormatInProjectAsync(
                commit: false,
                otherSource: OtherFile,
                projectXml: Net9AndNet11Project,
                source: "using System.Text;\n\nnamespace N;\n\npublic class Holder\n{\n    public int Size() => 1;\n}\n",
                targets: [
                    "net9.0",
                    "net11.0"
                ]);

        Assert
            .DoesNotContain(
                "using System.Text;",
                formatted);
    }

    [Fact]
    public async Task A_Using_Only_The_Older_Version_Needs_Is_Kept()
    {
        // From C# 14 an int[] receiver converts to a span, so net11.0 calls namespace N's span Has
        // and never needs the using; at C# 13 (net9.0) only the IEnumerable Has the using brings in
        // applies. Without the using the net9.0 build fails with CS1929.
        var formatted
            = await FormatInProjectAsync(
                commit: false,
                otherSource: "using System;\nusing System.Collections.Generic;\nnamespace N.Legacy\n{\n    public static class EnumerableHas\n    {\n        public static bool Has(this IEnumerable<int> items, int value) => true;\n    }\n}\nnamespace N\n{\n    public static class SpanHas\n    {\n        public static bool Has(this ReadOnlySpan<int> items, int value) => false;\n    }\n}\n",
                projectXml: Net9AndNet11Project,
                source: "using N.Legacy;\n\nnamespace N;\n\npublic static class Holder\n{\n    public static bool Run(int[] values) => values.Has(1);\n}\n",
                targets: [
                    "net9.0",
                    "net11.0"
                ]);

        Assert
            .Contains(
                "using N.Legacy;",
                formatted);
    }

    [Fact]
    public async Task An_Explicit_Type_Keeps_The_Cast_It_Needs()
    {
        // At C# 14 the cast looked redundant, and `int copy` then became `var copy`, a long the int
        // getter cannot return (CS0266).
        var formatted
            = await FormatInProjectAsync(
                commit: false,
                projectXml: Net9Project,
                source: "namespace N; public class Holder { private long field = 9; public int Value { get { int copy = (int)field; return copy; } } public long Raw() => field; }",
                targets: [
                    "net9.0"
                ]);

        Assert
            .Contains(
                "(int)field",
                formatted);
    }

    [Fact]
    public async Task An_Overload_Only_The_Projects_Version_Calls_Is_Kept()
    {
        // At C# 13 `values.Has(1)` calls the IEnumerable overload: an int[] receiver does not
        // convert to a span. From C# 14 it does, and the call takes the span overload, so read at
        // Roslyn's newest the IEnumerable overload looked unused. Without it the C# 13 build fails
        // with CS1929.
        var formatted
            = await FormatInProjectAsync(
                commit: false,
                projectXml: Net9Project,
                source: SpanOverloads(
                    ""),
                targets: [
                    "net9.0"
                ]);

        Assert
            .Contains(
                "this IEnumerable<int> items",
                formatted);
    }

    [Fact]
    public async Task An_Overload_Only_The_Projects_Version_Calls_Is_Kept_After_An_Earlier_Rule_Has_Rewritten_The_File()
    {
        // concat_to_interpolation rewrites Greet before unused_private_member runs, so that rule
        // binds the rewritten file, which must still read at C# 13.
        var formatted
            = await FormatInProjectAsync(
                commit: false,
                projectXml: Net9Project,
                source: SpanOverloads(
                    "    public static string Greet(string name) => \"Hello \" + name;\n"),
                targets: [
                    "net9.0"
                ]);

        Assert
            .Contains(
                "$\"Hello {name}\"",
                formatted);

        Assert
            .Contains(
                "this IEnumerable<int> items",
                formatted);
    }

    [Fact]
    public async Task An_Overload_Only_The_Projects_Version_Calls_Is_Kept_After_An_Unused_Member_Goes()
    {
        // unused_private_member removes Unused, then binds the reduced file again; that second look
        // must read it at C# 13 too.
        var formatted
            = await FormatInProjectAsync(
                commit: false,
                projectXml: Net9Project,
                source: SpanOverloads(
                    "    private static void Unused() { }\n"),
                targets: [
                    "net9.0"
                ]);

        Assert
            .DoesNotContain(
                "Unused",
                formatted);

        Assert
            .Contains(
                "this IEnumerable<int> items",
                formatted);
    }

    [Fact]
    public async Task An_Overload_Only_The_Projects_Version_Calls_Is_Kept_When_A_Todo_Marker_Is_Tagged()
    {
        // Tagging the marker rewrites the file before the first pass binds it; the tagged file
        // must still bind in its project, at C# 13.
        var formatted
            = await FormatInProjectAsync(
                commit: true,
                projectXml: Net9Project,
                source: SpanOverloads(
                    "    // TODO: tidy\n    public static int Size() => 1;\n"),
                targets: [
                    "net9.0"
                ]);

        Assert
            .Contains(
                "TODO(@",
                formatted);

        Assert
            .Contains(
                "this IEnumerable<int> items",
                formatted);
    }

    // The formatted text of FormatResultInProjectAsync's file, which csf must not have refused.
    private static async Task<string> FormatInProjectAsync(
        bool commit,
        string projectXml,
        string source,
        IReadOnlyList<string> targets,
        string? otherSource = null)
    {
        var formatResult
            = await FormatResultInProjectAsync(
                commit,
                projectXml,
                source,
                targets,
                otherSource);

        Assert
            .True(
                formatResult.Status != FormatStatus.Errored,
                formatResult.ErrorMessage);

        Assert
            .NotNull(
                formatResult.FormattedText);

        return formatResult
            .FormattedText;
    }

    // Writes a restored project (a project.assets.json newer than the project file, one target per
    // framework), loads it as the CLI does, publishes the workspace and formats Holder.cs, the
    // file of source; otherSource, when given, is a second file of the project, Other.cs.
    private static async Task<FormatResult> FormatResultInProjectAsync(
        bool commit,
        string projectXml,
        string source,
        IReadOnlyList<string> targets,
        string? otherSource = null)
    {
        SemanticModelProvider
            .SetActiveWorkspace(
                workspace: null,
                workspaceFingerprint: null);

        var directoryInfo
            = Directory
                .CreateTempSubdirectory(
                    prefix: "csf-langversion-");

        try
        {
            var projectPath
                = Path
                    .Combine(
                        directoryInfo.FullName,
                        "App.csproj");

            File
                .WriteAllText(
                    projectPath,
                    projectXml);

            var objDirectory
                = Directory
                    .CreateDirectory(
                        Path
                            .Combine(
                                directoryInfo.FullName,
                                "obj"));

            var assetsPath
                = Path
                    .Combine(
                        objDirectory.FullName,
                        "project.assets.json");

            File
                .WriteAllText(
                    assetsPath,
                    $$"""{ "targets": { {{string.Join(", ", targets.Select(target => $"\"{target}\": {{}}"))}} }, "libraries": {}, "packageFolders": {} }""");

            File
                .SetLastWriteTimeUtc(
                    assetsPath,
                    File
                        .GetLastWriteTimeUtc(
                            projectPath)
                        .AddMinutes(
                            1));

            var path
                = Path
                    .Combine(
                        directoryInfo.FullName,
                        "Holder.cs");

            File
                .WriteAllText(
                    path,
                    source);

            if (otherSource is not null)
            {
                File
                    .WriteAllText(
                        Path
                            .Combine(
                                directoryInfo.FullName,
                                "Other.cs"),
                        otherSource);
            }

            if (commit)
            {
                GitIgnoredWalkTests
                    .Git(
                        directoryInfo.FullName,
                        "init",
                        "-q");

                GitIgnoredWalkTests
                    .Git(
                        directoryInfo.FullName,
                        "add",
                        "Holder.cs");

                GitIgnoredWalkTests
                    .Git(
                        directoryInfo.FullName,
                        "-c",
                        "user.name=Test",
                        "-c",
                        "user.email=jane.doe@example.com",
                        "-c",
                        "commit.gpgsign=false",
                        "commit",
                        "-q",
                        "-m",
                        "init");
            }

            var prePassResult
                = await ParameterReorderPrePass
                    .RunAsync(
                        [
                            path
                        ],
                        memberReorderEnabled: true,
                        parameterReorderEnabled: true);

            SemanticModelProvider
                .SetActiveWorkspace(
                    hasGeneratedTrees: prePassResult
                        .WorkspaceModel
                        ?.HasGeneratedTrees
                        ?? false,
                    isFullySound: prePassResult
                        .WorkspaceModel
                        ?.IsFullySound
                        ?? false,
                    workspace: prePassResult.WorkspaceModel,
                    workspaceFingerprint: prePassResult.WorkspaceFingerprint);

            return await new FormatRunner(
                cache: null,
                resolver: CsfConfigResolver
                    .ForScope(
                        [
                            path
                        ]))
                .FormatAsync(
                    captureText: true,
                    checkOnly: false,
                    path: path,
                    useWorkspace: true);
        }
        finally
        {
            SemanticModelProvider
                .SetActiveWorkspace(
                    workspace: null,
                    workspaceFingerprint: null);

            foreach (var file in directoryInfo
                    .EnumerateFiles(
                        "*",
                        SearchOption.AllDirectories))
            {
                file
                    .Attributes
                    = FileAttributes.Normal;
            }

            directoryInfo
                .Delete(
                    recursive: true);
        }
    }

    // Two private overloads of an extension method: an int[] receiver calls the IEnumerable one
    // at C# 13 and the span one from C# 14; a span receiver calls the span one at both.
    private static string SpanOverloads(
        string moreMembers)
        => "using System;\nusing System.Collections.Generic;\nnamespace N;\n"
            + "public static class Holder\n{\n"
            + "    private static bool Has(this "
            + "IEnumerable<int> items, int value) => true;\n"
            + "    private static bool Has(this "
            + "ReadOnlySpan<int> items, int value) => false;\n"
            + "    public static bool Run(int[] values) => values.Has(1);\n"
            + "    public static bool "
            + "Direct(ReadOnlySpan<int> span) => span.Has(1);\n"
            + moreMembers
            + "}\n";
}
