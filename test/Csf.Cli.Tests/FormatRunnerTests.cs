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
    public async Task Out_Of_Plan2_Scope_Is_Errored_Gracefully()
    {
        // Try/catch/finally and using/lock/fixed/unsafe statements are Task 14 — until
        // those visitors land, BlockVisitor throws NotImplementedException for
        // unsupported statement kinds, which the runner surfaces as a graceful error
        // rather than crashing. (As of Tasks 12-13, `if`/`while`/`for`/`foreach`/
        // `do`/`switch` are supported; we use `try` here to keep the test green.)
        var path = Write("X.cs", "namespace Foo;\n\npublic class Bar\n{\n    public void M() { try { } catch { } }\n}\n");
        var result = await _runner.FormatAsync(path, checkOnly: false);
        Assert.Equal(FormatStatus.Errored, result.Status);
        Assert.Contains("unsupported in Plan 2", result.ErrorMessage);
    }
}
