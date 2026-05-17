using Xunit;

namespace Csf.Cli.Tests;

public class FormatRunnerTests : IDisposable
{
    private readonly string _tempDir;
    private readonly FormatRunner _runner = new();

    public FormatRunnerTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"csf-test-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
        {
            Directory.Delete(_tempDir, recursive: true);
        }
        GC.SuppressFinalize(this);
    }

    private string Write(string name, string content)
    {
        var path = Path.Combine(_tempDir, name);
        File.WriteAllText(path, content);
        return path;
    }

    [Fact]
    public async Task Already_Formatted_Empty_Class_Is_NoChange()
    {
        var path = Write("X.cs", "namespace Foo;\n\npublic class Bar { }\n");
        var result = await _runner.FormatAsync(path, checkOnly: false);
        Assert.Equal(FormatStatus.NoChange, result.Status);
    }

    [Fact]
    public async Task Misformatted_Empty_Class_Is_Changed()
    {
        var path = Write("X.cs", "namespace Foo;public class Bar{}");
        var result = await _runner.FormatAsync(path, checkOnly: false);
        Assert.Equal(FormatStatus.Changed, result.Status);

        var afterFormat = await File.ReadAllTextAsync(path);
        // Account for the BOM the writer adds:
        var withoutBom = afterFormat.TrimStart('﻿');
        Assert.Equal("namespace Foo;\n\npublic class Bar { }\n", withoutBom);
    }

    [Fact]
    public async Task CheckOnly_Does_Not_Write()
    {
        const string original = "namespace Foo;public class Bar{}";
        var path = Write("X.cs", original);
        var result = await _runner.FormatAsync(path, checkOnly: true);

        Assert.Equal(FormatStatus.Changed, result.Status);
        Assert.Equal(original, await File.ReadAllTextAsync(path));
    }

    [Fact]
    public async Task Parse_Error_Is_Errored()
    {
        var path = Write("X.cs", "namespace Foo;\npublic class { ;\n");
        var result = await _runner.FormatAsync(path, checkOnly: false);
        Assert.Equal(FormatStatus.Errored, result.Status);
        Assert.Contains("parse error", result.ErrorMessage);
    }

    [Fact]
    public async Task Standalone_Empty_Statement_Survives_Round_Trip()
    {
        // Regression (PR #56): a bare `;` is an EmptyStatementSyntax node that
        // NormalizeWhitespace does NOT collapse. If the formatter drops it, the
        // output is structurally different from the input and the round-trip check
        // fails, leaving the file unformatted. The `;` must survive verbatim.
        var path = Write("X.cs",
            "namespace Foo;\n\npublic class Bar\n{\n    public void F()\n    {\n        ;\n        System.Console.WriteLine();\n    }\n}\n");
        var result = await _runner.FormatAsync(path, checkOnly: false);

        Assert.NotEqual(FormatStatus.Errored, result.Status);
        Assert.Null(result.ErrorMessage);

        var afterFormat = (await File.ReadAllTextAsync(path)).TrimStart('﻿');
        Assert.Contains(";", afterFormat);
        Assert.True(
            RoundTripCheck.IsSafe(
                "namespace Foo;\n\npublic class Bar\n{\n    public void F()\n    {\n        ;\n        System.Console.WriteLine();\n    }\n}\n",
                afterFormat,
                out string? reason),
            reason);
    }

    [Fact]
    public async Task Public_Async_Method_Without_Suffix_Surfaces_Warning()
    {
        // Spec § 4.12 / Task 22 Step 2b: a public Task-returning method missing the
        // `Async` suffix is NOT auto-renamed (that would break callers) — instead the
        // AsyncSuffixRewriter records an advisory warning, which must reach the user
        // through FormatResult. A public bool member missing a prefix warns likewise.
        var path = Write("X.cs",
            "namespace Foo;\n\npublic class Bar\n{\n    public bool Ready { get; set; }\n\n    public System.Threading.Tasks.Task Load() => System.Threading.Tasks.Task.CompletedTask;\n}\n");
        var result = await _runner.FormatAsync(path, checkOnly: true, useWorkspace: true);

        Assert.NotEqual(FormatStatus.Errored, result.Status);
        Assert.Contains(result.Warnings, w => w.Contains("Load") && w.Contains("Async"));
        Assert.Contains(result.Warnings, w => w.Contains("Ready"));
    }

    [Fact]
    public async Task Out_Of_Plan2_Scope_Is_Errored_Gracefully()
    {
        // A construct still outside formatter scope triggers a visitor
        // NotImplementedException, which the runner surfaces as a graceful error
        // rather than crashing. A bare-body `lock` statement is the representative
        // here — accessor attributes (formerly the representative) came into scope
        // in Plan 4 / Task 11.
        var path = Write("X.cs", "namespace Foo;\n\npublic class Bar\n{\n    public void F()\n    {\n        lock (this) System.Console.WriteLine();\n    }\n}\n");
        var result = await _runner.FormatAsync(path, checkOnly: false);
        Assert.Equal(FormatStatus.Errored, result.Status);
        Assert.Contains("unsupported in Plan 2", result.ErrorMessage);
    }
}
