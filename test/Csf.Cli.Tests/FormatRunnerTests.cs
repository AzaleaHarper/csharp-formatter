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
            = Path.Combine(
                Path.GetTempPath(),
                $"csf-test-{Guid.NewGuid():N}");

        Directory.CreateDirectory(_tempDir);
    }

    // Nothing but blank lines, or usings the file does not need, leaves nothing to write: the
    // file becomes an empty one, and is right from then on.
    [Theory]
    [InlineData("\n")]
    [InlineData("\n\n\n")]
    [InlineData("  \n")]
    [InlineData(" ")]
    [InlineData("\r\n")]
    [InlineData("using System;\n")]
    [InlineData("using System;\r\nusing System.IO;\r\n")]
    public async Task A_File_With_Nothing_Left_In_It_Settles_In_One_Pass(
        string content)
    {
        var path
            = Write(
                content,
                "X.cs");

        var first
            = await _runner.FormatAsync(
                checkOnly: false,
                path: path);

        Assert.Equal(
            FormatStatus.Changed,
            first.Status);

        Assert.Equal(
            "",
            await File.ReadAllTextAsync(path));

        var second
            = await _runner.FormatAsync(
                checkOnly: true,
                path: path);

        Assert.Equal(
            FormatStatus.NoChange,
            second.Status);
    }

    [Fact]
    public async Task Already_Formatted_Empty_Class_Is_NoChange()
    {
        var path
            = Write(
                "namespace Foo;\n\npublic class Bar { }\n",
                "X.cs");

        var formatResult
            = await _runner.FormatAsync(
                checkOnly: false,
                path: path);

        Assert.Equal(
            FormatStatus.NoChange,
            formatResult.Status);
    }

    // The control: a file of no bytes is left at that.
    [Fact]
    public async Task An_Empty_File_Is_NoChange()
    {
        var path
            = Write(
                "",
                "X.cs");

        var formatResult
            = await _runner.FormatAsync(
                checkOnly: false,
                path: path);

        Assert.Equal(
            FormatStatus.NoChange,
            formatResult.Status);

        Assert.Empty(
            await File.ReadAllBytesAsync(path));
    }

    [Fact]
    public async Task Bare_Body_Lock_Is_Braced_And_Formatted()
    {
        // A bare-body control statement (`lock (x) Stmt;`, no braces) gets its braces (spec § 5),
        // so the file formats cleanly rather than erroring.
        var path
            = Write(
                "namespace Foo;\n\npublic class Bar\n{\n    public void F()\n    {\n        lock (this) Console.WriteLine();\n    }\n}\n",
                """X.cs""");

        var formatResult
            = await _runner.FormatAsync(
                checkOnly: false,
                path: path);

        Assert.NotEqual(
            FormatStatus.Errored,
            formatResult.Status);

        var afterFormat
            = (await File.ReadAllTextAsync(path))
                .TrimStart('﻿');

        Assert.Contains(
            "lock (this)\n        {\n            Console.WriteLine();\n        }",
            afterFormat);
    }

    [Fact]
    public async Task Branch_Dependent_Syntax_Is_Formatted_With_Both_Branches_Kept()
    {
        // A call whose closing `)` and `;` live inside an `#if DEBUG` / `#elif RELEASE` branch does
        // not parse with no symbols defined, but compiles in either build: csf formats it under
        // the sets it parses with (spec § 14).
        const string original
            = "public class C\n{\n    public string M(string a, string b)\n    {\n        var p = System.IO.Path.Combine(\n            a,\n            b\n#if DEBUG\n            ?? \"debug\");\n#elif RELEASE\n            ?? \"release\");\n#endif\n\n        return p;\n    }\n}\n";

        var path
            = Write(
                original,
                "X.cs");

        var formatResult
            = await _runner.FormatAsync(
                checkOnly: false,
                path: path);

        Assert.Equal(
            FormatStatus.Changed,
            formatResult.Status);

        Assert.Empty(formatResult.Warnings);

        Assert.EndsWith(
            "                b\n#if DEBUG\n                    ?? \"debug\");\n#elif RELEASE\n                    ?? \"release\");\n#endif\n\n        return p;\n    }\n}\n",
            await File.ReadAllTextAsync(path));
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
            = await _runner.FormatAsync(
                checkOnly: true,
                path: path);

        Assert.Equal(
            FormatStatus.Changed,
            formatResult.Status);

        Assert.Equal(
            original,
            await File.ReadAllTextAsync(path));
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
        {
            Directory.Delete(
                _tempDir,
                recursive: true);
        }

        GC.SuppressFinalize(this);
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
            = await _runner.FormatAsync(
                checkOnly: false,
                path: path);

        Assert.Equal(
            FormatStatus.Changed,
            formatResult.Status);

        var formatted
            = await File.ReadAllTextAsync(path);

        Assert.Contains(
            "public int X(",
            formatted);

        Assert.EndsWith(
            "}\n#error not yet ported\n",
            formatted);
    }

    [Fact]
    public async Task Format_Format_X_Equals_Format_X_For_Switch_Case_Else_Cluster()
    {
        // A single format() must reach a byte-stable fixed point. An
        // `if (cond) return X; else { ... }` directly in an unbraced switch `case` takes two passes:
        // on the first RedundantElse skips the `if` (outside a block the `else` is not provably
        // redundant) while CaseBodyBraceRewriter braces the case body, and the second flattens the
        // `else`. FormatRunner iterates the transform to a fixed point, so a second format() must be
        // a no-op.
        const string source
            = "public class C\n{\n    public int M(object node)\n    {\n        switch (node)\n        {\n            case 1:\n                if (node is null) return -1; else { Use(node); return 0; }\n            default:\n                return 2;\n        }\n    }\n\n    private void Use(object o) { }\n}\n";

        var path
            = Write(
                source,
                "X.cs");

        var firstResult
            = await _runner.FormatAsync(
                checkOnly: false,
                path: path);

        Assert.NotEqual(
            FormatStatus.Errored,
            firstResult.Status);

        var afterFirstFormat
            = await File.ReadAllTextAsync(path);

        var secondResult
            = await _runner.FormatAsync(
                checkOnly: false,
                path: path);

        var afterSecondFormat
            = await File.ReadAllTextAsync(path);

        // The crux: re-formatting the formatted file is a no-op — both the bytes
        // and the reported status agree the file is already at its fixed point.
        Assert.Equal(
            afterFirstFormat,
            afterSecondFormat);

        Assert.Equal(
            FormatStatus.NoChange,
            secondResult.Status);

        // And the fixed point is the FLATTENED form: the redundant `else` is gone.
        Assert.DoesNotContain(
            "else",
            afterFirstFormat);
    }

    [Fact]
    public async Task Labeled_Empty_Statement_Survives_Round_Trip()
    {
        // An EmptyStatementSyntax (`;`) is one NormalizeWhitespace does NOT collapse: the renderer
        // must emit a literal `;` or the round-trip check fails and the file is left unformatted.
        // A free-standing `;` in a block is dropped by RedundantEmptyStatementRewriter, but a LABELED
        // one (`end: ;`) is kept (the label needs a following statement), so it still exercises the
        // renderer.
        const string source
            = "namespace Foo;\n\npublic class Bar\n{\n    public void F()\n    {\n        goto end;\n    end: ;\n        System.Console.WriteLine();\n    }\n}\n";

        var path
            = Write(
                source,
                "X.cs");

        var formatResult
            = await _runner.FormatAsync(
                checkOnly: false,
                path: path);

        Assert.NotEqual(
            FormatStatus.Errored,
            formatResult.Status);

        Assert.Null(formatResult.ErrorMessage);

        var afterFormat
            = (await File.ReadAllTextAsync(path))
                .TrimStart('﻿');

        Assert.Contains(
            ";",
            afterFormat);

        Assert.True(
            RoundTripCheck.IsSafe(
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
            = await _runner.FormatAsync(
                checkOnly: false,
                path: path);

        Assert.Equal(
            FormatStatus.Changed,
            formatResult.Status);

        var afterFormat
            = await File.ReadAllTextAsync(path);

        // Account for the BOM the writer adds:
        var withoutBom
            = afterFormat.TrimStart('﻿');

        Assert.Equal(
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
            = await _runner.FormatAsync(
                checkOnly: false,
                path: path);

        Assert.Equal(
            FormatStatus.Errored,
            formatResult.Status);

        Assert.Contains(
            "parse error",
            formatResult.ErrorMessage);
    }

    // In strings, not in a golden case, where an editor would trim the spaces unseen.
    [Theory]
    [InlineData(
        "/// <summary>\n/// One\n/// \n/// two  \n/// </summary> \npublic class Basket { }\n",
        "/// <summary>\n/// One\n///\n/// two\n/// </summary>\npublic class Basket { }\n")]
    [InlineData(
        "/// One \r\n/// \r\npublic class Basket { }\r\n",
        "/// One\r\n///\r\npublic class Basket { }\r\n")]
    [InlineData(
        "/** One  \n two */\npublic class Basket { }\n",
        "/** One\n two */\npublic class Basket { }\n")]
    [InlineData(
        "#if ORCHARD\n/// One \npublic class Basket { }\n#else\n/// Two \npublic class Basket { }\n#endif\n",
        "#if ORCHARD\n/// One\npublic class Basket { }\n#else\n/// Two\npublic class Basket { }\n#endif\n")]
    public async Task Spaces_At_The_End_Of_A_Doc_Comment_Line_Are_Stripped(
        string content,
        string expected)
    {
        var path
            = Write(
                content,
                "X.cs");

        var formatResult
            = await _runner.FormatAsync(
                checkOnly: false,
                path: path);

        Assert.Null(formatResult.ErrorMessage);

        Assert.Equal(
            expected,
            await File.ReadAllTextAsync(path));
    }

    private string Write(
        string content,
        string name)
    {
        var path
            = Path.Combine(
                _tempDir,
                name);

        File.WriteAllText(
            path,
            content);

        return path;
    }
}
