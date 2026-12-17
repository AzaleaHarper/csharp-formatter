using Xunit;

namespace Csf.Cli.Tests;

public sealed class ParameterReorderPrePassTests
{
    [Fact]
    public async Task RunAsync_Publishes_The_Rewritten_Sibling_Tree_In_The_Workspace_Model()
    {
        // The reorder rewrites a DECLARATION in a sibling file (outside the formatting scope) and
        // its call site in the scoped file. The WorkspaceModel the pre-pass returns for publication
        // must serve the REWRITTEN sibling text: the pre-reorder tree binds the reordered call sites
        // against a stale signature, and a rule can then prove redundancy against that broken bind
        // (a needed `!` stripped). Without this test, dropping the WithRewrittenFiles fold would pass
        // every suite: the rewriter's error veto would quietly turn the rule off on reorder-touched
        // files instead.
        var directoryInfo
            = Directory.CreateTempSubdirectory(
                prefix: "csf-283-prepass-fold-");

        try
        {
            var callerPath
                = Path.Combine(
                    directoryInfo.FullName,
                    "A.cs");

            var siblingPath
                = Path.Combine(
                    directoryInfo.FullName,
                    "B.cs");

            const string siblingSource
                = """namespace Tiny { public class B { public static void Accept(string value, int n) { } } }""";

            File.WriteAllText(
                Path.Combine(
                    directoryInfo.FullName,
                    "Tiny.csproj"),
                """
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup>
                    <TargetFramework>net9.0</TargetFramework>
                  </PropertyGroup>
                </Project>
                """);

            File.WriteAllText(
                callerPath,
                """namespace Tiny { class A { void M() { B.Accept("x", 1); } } }""");

            File.WriteAllText(
                siblingPath,
                siblingSource);

            var prePassResult
                = await ParameterReorderPrePass.RunAsync(
                    [
                        callerPath,
                    ],
                    memberReorderEnabled: true,
                    parameterReorderEnabled: true);

            // Non-vacuous: the reorder DID rewrite the out-of-scope sibling declaration
            // (Accept's parameters alphabetize to (int n, string value)).
            Assert.True(
                prePassResult
                    .OutOfScope
                    .ContainsKey(
                        siblingPath));

            var publishedSiblingText
                = prePassResult
                    .WorkspaceModel!
                    .ProjectCompilationsContaining(
                        siblingPath)
                    .Single()
                    .SyntaxTreeFor(
                        siblingPath)!
                    .GetText()
                    .ToString();

            // The seam under test: the model handed back for publication serves the
            // REWRITTEN sibling text, not the on-disk pre-reorder original.
            Assert.Equal(
                prePassResult.OutOfScope[siblingPath],
                publishedSiblingText);

            Assert.NotEqual(
                siblingSource,
                publishedSiblingText);
        }
        finally
        {
            directoryInfo
                .Delete(
                    recursive: true);
        }
    }

    [Fact]
    public async Task RunAsync_Skips_Reorder_Silently_When_No_Project_Is_Found()
    {
        var directoryInfo
            = Directory.CreateTempSubdirectory();

        try
        {
            // A loose .cs file with no enclosing project: true file-only mode.
            // The reorder cannot run, but no disabled-reason is surfaced (no
            // degradation — the workspace simply has nothing to publish).
            var loosePath
                = Path.Combine(
                    directoryInfo.FullName,
                    "Loose.cs");

            File.WriteAllText(
                loosePath,
                "class Loose { void M(int b, int a) { } }");

            var prePassResult
                = await ParameterReorderPrePass.RunAsync(
                    [
                        loosePath,
                    ],
                    memberReorderEnabled: true,
                    parameterReorderEnabled: true);

            Assert.Empty(
                prePassResult.InScope);

            Assert.Null(
                prePassResult.ReorderDisabledReason);

            Assert.Empty(
                prePassResult.OutOfScope);
        }
        finally
        {
            directoryInfo
                .Delete(
                    recursive: true);
        }
    }

    [Fact]
    public async Task RunAsync_Writes_An_Out_Of_Scope_Call_With_Each_Comment_On_Its_Own_Argument()
    {
        // A caller file outside the formatting scope is written exactly as the reorder leaves it,
        // with no layout pass after: a comment after an argument moves with it, and the arguments
        // do not take their indentation along.
        var directoryInfo
            = Directory.CreateTempSubdirectory(
                prefix: "csf-reorder-comments-");

        try
        {
            var declarationPath
                = Path.Combine(
                    directoryInfo.FullName,
                    "A.cs");

            var callerPath
                = Path.Combine(
                    directoryInfo.FullName,
                    "B.cs");

            File.WriteAllText(
                Path.Combine(
                    directoryInfo.FullName,
                    "Tiny.csproj"),
                """
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup>
                    <TargetFramework>net9.0</TargetFramework>
                  </PropertyGroup>
                </Project>
                """);

            File.WriteAllText(
                declarationPath,
                """namespace Tiny { public class A { public static int Configure(int width, int height, int alpha) => width + height + alpha; } }""");

            File.WriteAllText(
                callerPath,
                "namespace Tiny\n{\n    class B\n    {\n        int M()\n        {\n            return A.Configure(\n                1, // the width\n                2,\n                3);\n        }\n    }\n}\n");

            var prePassResult
                = await ParameterReorderPrePass.RunAsync(
                    [
                        declarationPath,
                    ],
                    memberReorderEnabled: true,
                    parameterReorderEnabled: true);

            Assert.Equal(
                "namespace Tiny\n{\n    class B\n    {\n        int M()\n        {\n            return A.Configure(\n                3,\n                2,\n                1 // the width\n                );\n        }\n    }\n}\n",
                prePassResult.OutOfScope[callerPath]);
        }
        finally
        {
            directoryInfo
                .Delete(
                    recursive: true);
        }
    }
}
