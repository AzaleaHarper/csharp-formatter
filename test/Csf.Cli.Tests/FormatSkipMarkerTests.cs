using Csf.Layout;
using Csf.Workspace;
using Xunit;

namespace Csf.Cli.Tests;

/// <summary>
/// csf's own off-switch (spec § 15): <c>// @csformat-skip</c> before a file's first token
/// leaves the whole file untouched — not formatted, and no signature it declares nor call
/// it makes is reordered, so no other file changes for its sake.
/// </summary>
public sealed class FormatSkipMarkerTests
{
    // One project, each shape its own candidate (parameters `valueK, nK`, K = 1..14):
    // Decl.cs declares 1-13, Use.cs reaches each of them in one shape (an override and the
    // other half of two partial methods included), SkippedDecl.cs declares 14 and
    // UseOfSkippedDecl.cs calls it. With Use.cs and SkippedDecl.cs skipped, nothing is
    // reordered; without the marker (the control) every one of the 14 is.
    private const string DeclSource
        = """
        namespace Tiny
        {
            public class Calls { public static void Accept(string value1, int n1) { } }
            public class Made { public Made(string value2, int n2) { } }
            public class Typed { public Typed(string value3, int n3) { } }
            public class Based { public Based(string value4, int n4) { } }
            public class PrimaryBased { public PrimaryBased(string value5, int n5) { } }
            public class MarkAttribute : System.Attribute { public MarkAttribute(string value6, int n6) { } }
            public class Indexed { public int this[string value7, int n7] => 0; }
            public class CondIndexed { public int this[string value8, int n8] => 0; }
            public static class Extensions { public static void Extend(this Made made, string value9, int n9) { } }
            public class Documented { public static void Cited(string value10, int n10) { } }
            public partial class Halves
            {
                public partial void Run11(string value11, int n11) { }
                public partial void Run12(string value12, int n12);
            }
            public class Overridden { public virtual void Accept13(string value13, int n13) { } }
        }
        """;

    private const string SkippedDeclSource
        = """
        namespace Tiny { public class SkippedHome { public static void Take(string value14, int n14) { } } }
        """;

    private const string UseOfSkippedDeclSource
        = """
        namespace Tiny { public class TakesFromSkipped { public void M() { SkippedHome.Take("x", 14); } } }
        """;

    private const string UseSource
        = """
        namespace Tiny
        {
            /// <summary>Cites <see cref="Documented.Cited(string, int)"/>.</summary>
            public class Uses
            {
                public void M()
                {
                    Calls.Accept("x", 1);
                    var made = new Made("x", 2);
                    Typed typed = new("x", 3);
                    var indexed = new Indexed()["x", 7];
                    CondIndexed? cond = null;
                    var condIndexed = cond?["x", 8];
                    made.Extend("x", 9);
                }
            }
            public class Derived : Based { public Derived() : base("x", 4) { } }
            public class PrimaryDerived() : PrimaryBased("x", 5);
            [Mark("x", 6)] public class Marked { }
            public partial class Halves
            {
                public partial void Run11(string value11, int n11);
                public partial void Run12(string value12, int n12) { }
            }
            public class Overrides : Overridden { public override void Accept13(string value13, int n13) { } }
        }
        """;

    [Fact]
    public async Task A_Skipped_File_Is_Left_Byte_For_Byte_Even_When_It_Does_Not_Parse()
    {
        const string source
            = "// @csformat-skip\nnamespace Foo { public class Bar { public int Value=1; void M( { } } }\n";

        var directory
            = Directory
                .CreateTempSubdirectory(
                    "csf-skip")
                .FullName;

        var file
            = Path
                .Combine(
                    directory,
                    "Skipped.cs");

        await File
            .WriteAllTextAsync(
                file,
                source);

        var result
            = await new FormatRunner(
                resolver: CsfConfigResolver
                    .ForScope(
                        [
                            file,
                        ]))
                .FormatAsync(
                    checkOnly: false,
                    path: file,
                    useWorkspace: false);

        Assert
            .Equal(
                FormatStatus.NoChange,
                result
                    .Status);

        Assert
            .Empty(
                result
                    .Warnings);

        Assert
            .Equal(
                source,
                await File
                    .ReadAllTextAsync(
                        file));
    }

    [Theory]
    [InlineData("class C{}")]
    [InlineData("// @csformat-skip-rule(member-order)\nclass C{}")]
    [InlineData("// @csformat-skipped\nclass C{}")]
    [InlineData("/* @csformat-skip */\nclass C{}")]
    [InlineData("class C{} // @csformat-skip")]
    [InlineData("class C { string s = \"// @csformat-skip\"; }")]
    [InlineData("#if NEVER\n// @csformat-skip\n#endif\nclass C{}")]
    public void Any_Other_Comment_Or_Place_Does_Not(
        string source)
    {
        Assert
            .False(
                FormatSkipMarker
                    .IsPresent(
                        source));
    }

    [Theory]
    [InlineData("// @csformat-skip\nclass C{}")]
    [InlineData("// @csformat-skip: vendored\nclass C{}")]
    [InlineData("// Copyright header\n\n//   @csformat-skip (generated)\nusing System;\nclass C{}")]
    [InlineData("#if !NEVER\n// @csformat-skip\n#endif\nclass C{}")]
    [InlineData("// @csformat-skip\n#if FEATURE_X\nclass C{}\n#endif")]
    public void The_Marker_Before_The_First_Token_Switches_The_File_Off(
        string source)
    {
        Assert
            .True(
                FormatSkipMarker
                    .IsPresent(
                        source));
    }

    [Fact]
    public async Task The_Reorder_Changes_Nothing_A_Skipped_File_Declares_Or_Reaches()
    {
        var (
            prePassResult,
            paths)
            = await RunPrePassAsync(
                skipped: true);

        Assert
            .Empty(
                prePassResult
                    .OutOfScope);

        foreach (var (path, text) in prePassResult
            .InScope)
        {
            for (
                var k = 1;
                k <= 14;
                k++)
            {
                Assert
                    .DoesNotContain(
                        $"int n{k}, string value{k}",
                        text);
            }

            Assert
                .DoesNotContain(
                    "Take(14,",
                    text);

            Assert
                .DoesNotContain(
                    "n14:",
                    text);
        }

        Assert
            .False(
                prePassResult
                    .InScope
                    .ContainsKey(
                        paths
                            .UseOfSkippedDecl));
    }

    [Fact]
    public async Task Without_The_Marker_Every_Shape_Is_Reordered()
    {
        // The control for the test above: each of the 14 is a candidate the reorder takes
        // when no file is skipped, so the test above holds them back by the marker alone.
        var (
            prePassResult,
            paths)
            = await RunPrePassAsync(
                skipped: false);

        var reordered
            = prePassResult
                .InScope[paths.Decl]
                + prePassResult
                    .InScope[paths.SkippedDecl];

        var notReordered
            = Enumerable
                .Range(
                    1,
                    14)
                .Where(
                    k => !reordered
                        .Contains(
                            $"int n{k}, string value{k}",
                            StringComparison.Ordinal))
                .ToList();

        Assert
            .Equal(
                [],
                notReordered);
    }

    private static async Task<(ParameterReorderPrePass.PrePassResult PrePassResult, (string Decl, string SkippedDecl, string UseOfSkippedDecl) Paths)> RunPrePassAsync(
        bool skipped)
    {
        var directoryInfo
            = Directory
                .CreateTempSubdirectory(
                    prefix: "csf-skip-reorder-");

        try
        {
            File
                .WriteAllText(
                    Path
                        .Combine(
                            directoryInfo
                                .FullName,
                            "Tiny.csproj"),
                    """
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup>
                    <TargetFramework>net9.0</TargetFramework>
                    <Nullable>enable</Nullable>
                    <GenerateDocumentationFile>true</GenerateDocumentationFile>
                    <NoWarn>CS1591</NoWarn>
                  </PropertyGroup>
                </Project>
                """);

            var marker
                = skipped
                    ? "// @csformat-skip\n"
                    : "";

            string Write(
                string name,
                string text)
            {
                var path
                    = Path
                        .Combine(
                            directoryInfo
                                .FullName,
                            name);

                File
                    .WriteAllText(
                        path,
                        text);

                return path;
            }

            var decl
                = Write(
                    "Decl.cs",
                    DeclSource);

            var use
                = Write(
                    "Use.cs",
                    $"{marker}{UseSource}");

            var skippedDecl
                = Write(
                    "SkippedDecl.cs",
                    $"{marker}{SkippedDeclSource}");

            var useOfSkippedDecl
                = Write(
                    "UseOfSkippedDecl.cs",
                    UseOfSkippedDeclSource);

            var prePassResult
                = await ParameterReorderPrePass
                    .RunAsync(
                        [
                            decl,
                            use,
                            skippedDecl,
                            useOfSkippedDecl,
                        ],
                        memberReorderEnabled: false,
                        parameterReorderEnabled: true);

            return (
                prePassResult,
                (
                    decl,
                    skippedDecl,
                    useOfSkippedDecl));
        }
        finally
        {
            directoryInfo
                .Delete(
                    recursive: true);
        }
    }
}
