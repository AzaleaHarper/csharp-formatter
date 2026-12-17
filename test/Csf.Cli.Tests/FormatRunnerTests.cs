using Xunit;

namespace Csf.Cli.Tests;

public class FormatRunnerTests
    : IDisposable
{
    private readonly FormatRunner _runner
        = new();

    private readonly string _tempDir;

    public FormatRunnerTests()
    {
        _tempDir
            = Path
                .Combine(
                    Path.GetTempPath(),
                    $"csf-test-{Guid.NewGuid():N}");

        Directory
            .CreateDirectory(
                _tempDir);
    }

    [Fact]
    public async Task Already_Formatted_Empty_Class_Is_NoChange()
    {
        var path
            = Write(
                "namespace Foo;\n\npublic class Bar { }\n",
                "X.cs");

        var formatResult
            = await _runner
                .FormatAsync(
                    checkOnly: false,
                    path: path);

        Assert
            .Equal(
                FormatStatus.NoChange,
                formatResult
                    .Status);
    }

    [Fact]
    public async Task Bare_Body_Lock_Is_Braced_And_Formatted()
    {
        // A bare-body control statement (`lock (x) Stmt;`, no braces) used to be
        // out of scope and surface a graceful NotImplementedException error.
        // BareEmbeddedStatementBraceRewriter now wraps the embedded statement in
        // `{ }` (spec § 5), so the file formats cleanly rather than erroring.
        var path
            = Write(
                "namespace Foo;\n\npublic class Bar\n{\n    public void F()\n    {\n        lock (this) Console.WriteLine();\n    }\n}\n",
                """X.cs""");

        var formatResult
            = await _runner
                .FormatAsync(
                    checkOnly: false,
                    path: path);

        Assert
            .NotEqual(
                FormatStatus.Errored,
                formatResult
                    .Status);

        var afterFormat
            = (await File
                .ReadAllTextAsync(
                    path))
                .TrimStart(
                    '﻿');

        Assert
            .Contains(
                "lock (this)\n        {\n            Console.WriteLine();\n        }",
                afterFormat);
    }

    [Fact]
    public async Task Branch_Dependent_Syntax_Is_Left_Unchanged_Not_Errored()
    {
        // Issue #238: a call whose closing `)` and `;` live inside an `#if DEBUG` /
        // `#elif RELEASE` branch does not parse under csf's symbol-agnostic configuration,
        // but compiles cleanly under any real build config. csf must leave it UNCHANGED
        // (a non-fatal advisory), never ERROR or corrupt it.
        const string original
            = "public class C\n{\n    public string M(string a, string b)\n    {\n        var p = System.IO.Path.Combine(\n            a,\n            b\n#if DEBUG\n            ?? \"debug\");\n#elif RELEASE\n            ?? \"release\");\n#endif\n\n        return p;\n    }\n}\n";

        var path
            = Write(
                original,
                "X.cs");

        var formatResult
            = await _runner
                .FormatAsync(
                    checkOnly: false,
                    path: path);

        Assert
            .Equal(
                FormatStatus.NoChange,
                formatResult
                    .Status);

        Assert
            .NotEmpty(
                formatResult
                    .Warnings);

        Assert
            .Equal(
                original,
                await File
                    .ReadAllTextAsync(
                        path));
    }

    [Fact]
    public async Task CheckOnly_Does_Not_Write()
    {
        const string original
            = "namespace Foo;public class Bar{}";

        var path
            = Write(
                original,
                "X.cs");

        var formatResult
            = await _runner
                .FormatAsync(
                    checkOnly: true,
                    path: path);

        Assert
            .Equal(
                FormatStatus.Changed,
                formatResult
                    .Status);

        Assert
            .Equal(
                original,
                await File
                    .ReadAllTextAsync(
                        path));
    }

    public void Dispose()
    {
        if (Directory
            .Exists(
                _tempDir))
        {
            Directory
                .Delete(
                    _tempDir,
                    recursive: true);
        }

        GC
            .SuppressFinalize(
                this);
    }

    [Fact]
    public async Task Error_Directive_File_Is_Formatted()
    {
        // Roslyn reports the directive as CS1029 at Error severity on a complete tree; the
        // parse-error gate must not read it as a parse error.
        var path
            = Write(
                "namespace Foo;\npublic class Bar{public int X(int a){return a;}}\n#error not yet ported\n",
                "X.cs");

        var formatResult
            = await _runner
                .FormatAsync(
                    checkOnly: false,
                    path: path);

        Assert
            .Equal(
                FormatStatus.Changed,
                formatResult
                    .Status);

        var formatted
            = await File
                .ReadAllTextAsync(
                    path);

        Assert
            .Contains(
                "public int X(",
                formatted);

        Assert
            .EndsWith(
                "}\n#error not yet ported\n",
                formatted);
    }

    [Fact]
    public async Task Format_Format_X_Equals_Format_X_For_Switch_Case_Else_Cluster()
    {
        // Issue #251: a single format() must reach a byte-stable fixed point —
        // format(format(x)) == format(x). The brace-cluster mechanism: an
        // `if (cond) return X; else { ... }` sitting DIRECTLY in an (unbraced)
        // switch `case` is a 2-pass input on the old per-file path. Pass 1
        // RedundantElse skips the `if` (it is not inside a block, so the `else`
        // is not provably redundant), but CaseBodyBraceRewriter braces the case
        // body; pass 2 then sees the `if` inside a block and flattens the `else`.
        // FormatRunner now iterates the transform to a fixed point, so ONE
        // format() already produces the flattened form and a SECOND format() is
        // a no-op. This test formats once, snapshots, formats again, and asserts
        // the two outputs are byte-identical.
        const string source
            = "public class C\n{\n    public int M(object node)\n    {\n        switch (node)\n        {\n            case 1:\n                if (node is null) return -1; else { Use(node); return 0; }\n            default:\n                return 2;\n        }\n    }\n\n    private void Use(object o) { }\n}\n";

        var path
            = Write(
                source,
                "X.cs");

        var firstResult
            = await _runner
                .FormatAsync(
                    checkOnly: false,
                    path: path);

        Assert
            .NotEqual(
                FormatStatus.Errored,
                firstResult
                    .Status);

        var afterFirstFormat
            = await File
                .ReadAllTextAsync(
                    path);

        var secondResult
            = await _runner
                .FormatAsync(
                    checkOnly: false,
                    path: path);

        var afterSecondFormat
            = await File
                .ReadAllTextAsync(
                    path);

        // The crux: re-formatting the formatted file is a no-op — both the bytes
        // and the reported status agree the file is already at its fixed point.
        Assert
            .Equal(
                afterFirstFormat,
                afterSecondFormat);

        Assert
            .Equal(
                FormatStatus.NoChange,
                secondResult
                    .Status);

        // And the fixed point is the FLATTENED form: the redundant `else` is gone.
        Assert
            .DoesNotContain(
                "else",
                afterFirstFormat);
    }

    [Fact]
    public async Task Labeled_Empty_Statement_Survives_Round_Trip()
    {
        // Regression (PR #56): an EmptyStatementSyntax (`;`) is one NormalizeWhitespace
        // does NOT collapse — the renderer must emit a literal `;` or the round-trip
        // check fails and the file is left unformatted. The case that MUST survive is a
        // LABELED empty statement (`end: ;`): RedundantEmptyStatementRewriter drops a
        // free-standing `;` in a block (a no-op), but keeps a labeled one (the label
        // needs a following statement), so this still guards the renderer's
        // empty-statement fidelity for the statements that are kept.
        const string source
            = "namespace Foo;\n\npublic class Bar\n{\n    public void F()\n    {\n        goto end;\n    end: ;\n        System.Console.WriteLine();\n    }\n}\n";

        var path
            = Write(
                source,
                "X.cs");

        var formatResult
            = await _runner
                .FormatAsync(
                    checkOnly: false,
                    path: path);

        Assert
            .NotEqual(
                FormatStatus.Errored,
                formatResult
                    .Status);

        Assert
            .Null(
                formatResult
                    .ErrorMessage);

        var afterFormat
            = (await File
                .ReadAllTextAsync(
                    path))
                .TrimStart(
                    '﻿');

        Assert
            .Contains(
                ";",
                afterFormat);

        Assert
            .True(
                RoundTripCheck
                    .IsSafe(
                        out string? reason,
                        afterFormat,
                        source),
                reason);
    }

    [Fact]
    public async Task Misformatted_Empty_Class_Is_Changed()
    {
        var path
            = Write(
                "namespace Foo;public class Bar{}",
                "X.cs");

        var formatResult
            = await _runner
                .FormatAsync(
                    checkOnly: false,
                    path: path);

        Assert
            .Equal(
                FormatStatus.Changed,
                formatResult
                    .Status);

        var afterFormat
            = await File
                .ReadAllTextAsync(
                    path);

        // Account for the BOM the writer adds:
        var withoutBom
            = afterFormat
                .TrimStart(
                    '﻿');

        Assert
            .Equal(
                "namespace Foo;\n\npublic class Bar { }\n",
                withoutBom);
    }

    [Fact]
    public async Task Parse_Error_Is_Errored()
    {
        var path
            = Write(
                "namespace Foo;\npublic class { ;\n",
                "X.cs");

        var formatResult
            = await _runner
                .FormatAsync(
                    checkOnly: false,
                    path: path);

        Assert
            .Equal(
                FormatStatus.Errored,
                formatResult
                    .Status);

        Assert
            .Contains(
                "parse error",
                formatResult
                    .ErrorMessage);
    }

    private string Write(
        string content,
        string name)
    {
        var path
            = Path
                .Combine(
                    _tempDir,
                    name);

        File
            .WriteAllText(
                path,
                content);

        return path;
    }
}
