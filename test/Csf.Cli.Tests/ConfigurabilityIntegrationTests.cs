using System.Text;
using Csf.Workspace;
using Xunit;

namespace Csf.Cli.Tests;

/// <summary>
/// End-to-end proof that a <c>.editorconfig</c> <c>csf_rule_&lt;id&gt; = false</c> key disables
/// the matching rewriter through the whole CLI path: <see cref="CsfConfigResolver"/> →
/// <see cref="FormatRunner"/> → <see cref="Csf.Layout.CSharpDocBuilder"/> → semantic pipeline.
/// </summary>
/// <remarks>
/// The fixture writes a file with a plainly-unused <c>using System.Text;</c> and formats it in
/// workspace mode. With no active workspace, <c>SemanticModelProvider.ForSingleTree</c> returns a
/// BCL-only model, which is enough for <c>UnusedUsingRewriter</c> to flag the unused
/// <c>System.*</c> using. The disabled run must keep it; the baseline run must remove it — so the
/// difference is attributable solely to the config key.
/// </remarks>
public sealed class ConfigurabilityIntegrationTests
    : IDisposable
{
    // .editorconfig text that disables every semantic rule AND member-reorder, exercising
    // the fast-path that nulls the rewrite SemanticModel when no semantic work is needed.
    private const string AllSemanticRulesDisabledEditorConfig
        = "root = true\n"
        + "[*.cs]\n"
        + "csf_reorder_members = false\n"
        + "csf_rule_compound_assignment = false\n"
        + "csf_rule_concat_to_interpolation = false\n"
        + "csf_rule_invert_if = false\n"
        + "csf_rule_linq_query_to_method = false\n"
        + "csf_rule_long_string_to_raw = false\n"
        + "csf_rule_null_check_to_pattern = false\n"
        + "csf_rule_redundant_base_qualifier = false\n"
        + "csf_rule_redundant_cast = false\n"
        + "csf_rule_redundant_else = false\n"
        + "csf_rule_redundant_null_forgiving = false\n"
        + "csf_rule_strip_redundant_parens = false\n"
        + "csf_rule_switch_to_expression = false\n"
        + "csf_rule_target_typed_default = false\n"
        + "csf_rule_target_typed_new = false\n"
        + "csf_rule_this_qualifier_strip = false\n"
        + "csf_rule_unused_using = false\n"
        + "csf_rule_var_vs_explicit = false\n";

    // A single-member class with a nested statement inside a method body, so there is a
    // line indented two levels (the statement). One member means member-reorder is a
    // no-op, keeping the only observable change the indent width threaded from the config.
    private const string IndentFixtureSource
        = "namespace Demo;\n\npublic class Baz\n{\n    public int Twice(int n)\n    {\n        return n * 2;\n    }\n}\n";

    // csf keeps each file's own line endings (see LineEndings): end_of_line decides only for a
    // file with no line break yet, and a file mixing the two is left alone. A CRLF checkout must
    // format exactly like an LF one, multi-line doc comments and the newlines inside strings
    // included.
    private const string LineBreakSensitiveSource
        = "namespace Demo;\n\n/// <summary>\n/// Two lines\n/// of doc.\n/// </summary>\npublic class Docs\n{\n    public string Text = @\"line one\nline two\";\n\n    public string Raw = \"\"\"\n        raw one\n        raw two\n        \"\"\";\n}\n";

    // A method declared before an instance field: by default csf moves the field ahead of the
    // method; with csf_reorder_members = false the source order survives.
    private const string MethodBeforeFieldSource
        = "namespace Demo;\n\npublic class Bar\n{\n    public int Method() => 0;\n\n    public int Field;\n}\n";

    // A file with a bare-if body (syntactic target) and an explicit null-equality check
    // (target for null_check_to_pattern). With all semantic rules disabled the null check
    // must survive unchanged; the syntactic brace rewriter must still add the missing braces.
    private const string NullCheckWithBareIfSource
        = "namespace Demo;\n\npublic class FastPath\n{\n"
        + "    private object _x;\n\n"
        + "    public void M()\n    {\n        if (_x == null) { }\n\n"
        + "        if (IsCondition())\n            DoWork();\n    }\n\n"
        + "    private bool IsCondition() => true;\n\n"
        + "    private void DoWork() { }\n}\n";

    // Self-contained, so a BCL-only model resolves the field. The arithmetic keeps the chain
    // layout from splitting `this.value` over two lines, so the formatted text holds `this.value`
    // exactly when this_qualifier_strip is off.
    private const string ThisQualifierSource
        = "namespace Demo;\n\npublic class Qual\n{\n    private int value;\n\n    public int Double()\n    {\n        return this.value + this.value;\n    }\n}\n";

    private const string TwoGroupUsingsSource
        = "using Zebra;\nusing System;\n\nnamespace Demo;\n\npublic class U\n{\n    public int Value { get; set; }\n}\n";

    private const string UnusedUsingLine
        = "using System.Text;";

    private readonly string _tempDir;

    public ConfigurabilityIntegrationTests()
    {
        _tempDir
            = Path.Combine(
                Path.GetTempPath(),
                $"csf-config-test-{Guid.NewGuid():N}");

        Directory.CreateDirectory(
            _tempDir);
    }

    [Fact]
    public async Task All_Semantic_Rules_Disabled_Still_Formats_Syntactically()
    {
        // With no semantic work the rewrite runs without a SemanticModel: syntactic formatting must
        // still run, and null_check_to_pattern must not fire.
        WriteEditorConfig(
            AllSemanticRulesDisabledEditorConfig);

        var fastPath
            = Path.Combine(
                _tempDir,
                "FastPath.cs");

        File.WriteAllText(
            fastPath,
            NullCheckWithBareIfSource);

        var formatResult
            = await FormatWithWorkspaceResolverForAsync(
                fastPath);

        var text
            = await File.ReadAllTextAsync(
                fastPath);

        // The syntactic brace rewriter still ran: the bare `if` body gains braces.
        Assert.Equal(
            FormatStatus.Changed,
            formatResult.Status);

        Assert.Contains(
            "{\n            DoWork();\n        }",
            text);

        // The semantic pipeline was skipped: `_x == null` stays as written.
        Assert.Contains(
            "_x == null",
            text);

        Assert.DoesNotContain(
            "_x is null",
            text);
    }

    private static async Task<FormatResult> FormatWithWorkspaceResolverForAsync(
        string filePath)
    {
        var csfConfigResolver
            = CsfConfigResolver.ForScope(
                [
                    filePath,
                ]);

        var csfOptions
            = csfConfigResolver
                .For(
                    Path.GetFullPath(
                        filePath));

        FormatRunner formatRunner
            = new(
                memberReorderEnabled: csfOptions.ReorderMembers,
                resolver: csfConfigResolver);

        var formatResult
            = await formatRunner
                .FormatAsync(
                    checkOnly: false,
                    path: filePath,
                    useWorkspace: true);

        Assert.NotEqual(
            FormatStatus.Errored,
            formatResult.Status);

        return formatResult;
    }

    [Fact]
    public async Task Charset_Utf8_Bom_Added_To_Otherwise_Byte_Stable_File()
    {
        // A file whose text csf leaves alone must still gain a BOM under charset = utf-8-bom: the
        // BOM lives in the encoding, not the decoded text, so a text-only change check would report
        // NoChange and skip the write. The text is made canonical first and the default write's BOM
        // stripped, so only the BOM is outstanding.
        var path
            = WriteWhitespaceFixture();

        await FormatWhitespaceFixtureAsync(
            path);

        await StripBomAsync(
            path);

        WriteEditorConfig(
            "root = true\n[*.cs]\ncharset = utf-8-bom\n");

        var formatResult
            = await FormatWhitespaceFixtureAsync(
                path);

        Assert.Equal(
            FormatStatus.Changed,
            formatResult.Status);

        Assert.Equal(
            new byte[]
            {
                0xEF,
                0xBB,
                0xBF,
            },
            (await File.ReadAllBytesAsync(
                path))[..3]);
    }

    // Rewrites the file's decoded text as UTF-8 without a BOM, so a follow-up format has only the
    // BOM outstanding.
    private static async Task StripBomAsync(
        string path)
        => await File.WriteAllTextAsync(
            path,
            await File.ReadAllTextAsync(
                path),
            new UTF8Encoding(
                encoderShouldEmitUTF8Identifier: false));

    [Fact]
    public async Task Charset_Utf8_Bom_Writes_Bom()
    {
        WriteEditorConfig(
            "root = true\n[*.cs]\ncharset = utf-8-bom\n");

        var path
            = WriteWhitespaceFixture();

        await FormatWhitespaceFixtureAsync(
            path);

        var bytes
            = await File.ReadAllBytesAsync(
                path);

        Assert.Equal(
            new byte[]
            {
                0xEF,
                0xBB,
                0xBF,
            },
            bytes[..3]);
    }

    [Fact]
    public async Task Crlf_Checkout_Formats_Exactly_Like_Lf_Checkout()
    {
        var lfPath
            = WriteFixture(
                "Lf.cs",
                LineBreakSensitiveSource);

        var crlfPath
            = WriteFixture(
                "Crlf.cs",
                Crlf(
                    LineBreakSensitiveSource));

        await FormatWhitespaceFixtureAsync(
            lfPath);

        await FormatWhitespaceFixtureAsync(
            crlfPath);

        Assert.Equal(
            await File.ReadAllTextAsync(
                lfPath),
            (await File.ReadAllTextAsync(
                crlfPath))
                .Replace(
                    "\r\n",
                    "\n"));
    }

    [Fact]
    public async Task Crlf_File_Is_Formatted_And_Keeps_Crlf()
    {
        var path
            = WriteFixture(
                "Docs.cs",
                Crlf(
                    LineBreakSensitiveSource));

        var formatResult
            = await FormatWhitespaceFixtureAsync(
                path);

        Assert.Equal(
            FormatStatus.Changed,
            formatResult.Status);

        var text
            = await File.ReadAllTextAsync(
                path);

        AssertAllCrlf(
            text);

        // The strings' newlines are part of their values: back byte for byte.
        Assert.Contains(
            "@\"line one\r\nline two\"",
            text);

        Assert.Contains(
            "raw one\r\n",
            text);
    }

    [Fact]
    public async Task Crlf_File_Is_Idempotent()
    {
        var path
            = WriteFixture(
                "Docs.cs",
                Crlf(
                    LineBreakSensitiveSource));

        await FormatWhitespaceFixtureAsync(
            path);

        var afterFirstFormat
            = await File.ReadAllBytesAsync(
                path);

        var formatResult
            = await FormatWhitespaceFixtureAsync(
                path);

        // The second pass is a no-op: no phantom re-write, no round-trip break.
        Assert.Equal(
            FormatStatus.NoChange,
            formatResult.Status);

        Assert.Equal(
            afterFirstFormat,
            await File.ReadAllBytesAsync(
                path));
    }

    [Fact]
    public async Task Disabling_Explicit_Access_Rule_Keeps_Missing_Access_Modifiers()
    {
        WriteEditorConfig(
            "root = true\n[*.cs]\ncsf_rule_explicit_access = false\n");

        var path
            = Path.Combine(
                _tempDir,
                "NoAccess.cs");

        // A class member without an explicit access modifier — ExplicitAccessRewriter
        // would normally add `private`. With the rule disabled the modifier must stay absent.
        File.WriteAllText(
            path,
            "namespace Demo;\n\npublic class NoAccess\n{\n    int _field;\n}\n");

        await FormatWithResolverForAsync(
            path);

        var text
            = await File.ReadAllTextAsync(
                path);

        Assert.DoesNotContain(
            "private",
            text);
    }

    [Fact]
    public async Task Disabling_Member_Reorder_Keeps_Members_In_Source_Order()
    {
        WriteEditorConfig(
            "root = true\n[*.cs]\ncsf_reorder_members = false\n");

        var barPath
            = WriteMethodBeforeField();

        await FormatFileOnlyWithResolverForAsync(
            barPath);

        Assert.True(
            MembersStayInSourceOrder(
                await File.ReadAllTextAsync(
                    barPath)));
    }

    [Fact]
    public async Task Disabling_Modifier_Order_Rule_Keeps_Disordered_Modifiers()
    {
        WriteEditorConfig(
            "root = true\n[*.cs]\ncsf_rule_modifier_order = false\n");

        var path
            = Path.Combine(
                _tempDir,
                "DisorderedModifiers.cs");

        // A method with modifiers in an order ModifierOrderRewriter would normalize
        // (static before public). With the rule disabled the original order must survive.
        File.WriteAllText(
            path,
            "namespace Demo;\n\npublic class DisorderedModifiers\n{\n    static public int Value() => 0;\n}\n");

        await FormatWithResolverForAsync(
            path);

        Assert.Contains(
            "static public",
            await File.ReadAllTextAsync(
                path));
    }

    [Fact]
    public async Task Disabling_Unused_Using_Rule_Keeps_The_Unused_Using()
    {
        WriteEditorConfig(
            "root = true\n[*.cs]\ncsf_rule_unused_using = false\n");

        var fooPath
            = WriteFoo();

        await FormatWithResolverForAsync(
            fooPath);

        Assert.Contains(
            UnusedUsingLine,
            await File.ReadAllTextAsync(
                fooPath));
    }

    public void Dispose()
    {
        if (Directory.Exists(
            _tempDir))
        {
            Directory.Delete(
                _tempDir,
                recursive: true);
        }

        GC.SuppressFinalize(
            this);
    }

    [Fact]
    public async Task End_Of_Line_Crlf_Does_Not_Convert_An_Lf_File()
    {
        WriteEditorConfig(
            "root = true\n[*.cs]\nend_of_line = crlf\n");

        var path
            = WriteFixture(
                "Docs.cs",
                LineBreakSensitiveSource);

        await FormatWhitespaceFixtureAsync(
            path);

        Assert.DoesNotContain(
            '\r',
            await File.ReadAllTextAsync(
                path));
    }

    [Fact]
    public async Task End_Of_Line_Decides_For_A_File_Without_Line_Breaks()
    {
        WriteEditorConfig(
            "root = true\n[*.cs]\nend_of_line = crlf\n");

        var path
            = WriteFixture(
                "OneLine.cs",
                "namespace Demo; public class OneLine { }");

        await FormatWhitespaceFixtureAsync(
            path);

        AssertAllCrlf(
            await File.ReadAllTextAsync(
                path));
    }

    [Fact]
    public async Task End_Of_Line_Lf_Does_Not_Convert_A_Crlf_File()
    {
        WriteEditorConfig(
            "root = true\n[*.cs]\nend_of_line = lf\n");

        var path
            = WriteFixture(
                "Docs.cs",
                Crlf(
                    LineBreakSensitiveSource));

        await FormatWhitespaceFixtureAsync(
            path);

        AssertAllCrlf(
            await File.ReadAllTextAsync(
                path));
    }

    private static string Crlf(
        string lfText)
        => lfText
            .Replace(
                "\n",
                "\r\n");

    private static void AssertAllCrlf(
        string text)
    {
        Assert.Contains(
            "\r\n",
            text);

        // Stripping every \r\n leaves no lone \n (and no lone \r).
        Assert.DoesNotContain(
            '\n',
            text
                .Replace(
                    "\r\n",
                    ""));

        Assert.DoesNotContain(
            '\r',
            text
                .Replace(
                    "\r\n",
                    ""));
    }

    [Fact]
    public async Task Indent_Size_Two_Produces_Two_Space_Indentation()
    {
        WriteEditorConfig(
            "root = true\n[*.cs]\nindent_size = 2\n");

        var bazPath
            = WriteIndentFixture();

        await FormatIndentFixtureWithResolverForAsync(
            bazPath);

        // One indent level is 2 spaces (the configured width), not csf's default 4.
        Assert.Equal(
            2,
            OneIndentLevelWidth(
                await File.ReadAllTextAsync(
                    bazPath)));
    }

    [Fact]
    public async Task Insert_Final_Newline_False_Strips_Trailing_Newline()
    {
        WriteEditorConfig(
            "root = true\n[*.cs]\ninsert_final_newline = false\n");

        var path
            = WriteWhitespaceFixture();

        await FormatWhitespaceFixtureAsync(
            path);

        var text
            = await File.ReadAllTextAsync(
                path);

        Assert.False(
            text
                .EndsWith(
                    '\n'),
            "insert_final_newline = false must strip the trailing newline");
    }

    [Fact]
    public async Task Mixed_Line_Endings_Leave_The_File_Unchanged()
    {
        var path
            = WriteFixture(
                "Mixed.cs",
                "namespace Demo;\r\n\r\npublic class Mixed\n{\r\n    public string Text = @\"a\r\nb\";\r\n}\r\n");

        var before
            = await File.ReadAllBytesAsync(
                path);

        var formatResult
            = await FormatWhitespaceFixtureAsync(
                path);

        Assert.Equal(
            FormatStatus.NoChange,
            formatResult.Status);

        Assert.Contains(
            formatResult.Warnings,
            warning => warning
                .Contains(
                    "mixes line endings",
                    StringComparison.Ordinal));

        Assert.Equal(
            before,
            await File.ReadAllBytesAsync(
                path));
    }

    private string WriteFixture(
        string name,
        string text)
    {
        var path
            = Path.Combine(
                _tempDir,
                name);

        File.WriteAllText(
            path,
            text);

        return path;
    }

    [Fact]
    public async Task Nested_Editorconfig_Overrides_Parent_End_To_End()
    {
        // The nearest .editorconfig wins: the sub-directory's indent_size = 2 over the root's 4.
        WriteEditorConfig(
            "root = true\n[*.cs]\nindent_size = 4\n");

        var subDir
            = Directory.CreateDirectory(
                Path.Combine(
                    _tempDir,
                    "sub"))
                .FullName;

        File.WriteAllText(
            Path.Combine(
                subDir,
                ".editorconfig"),
            "[*.cs]\nindent_size = 2\n");

        var subFooPath
            = Path.Combine(
                subDir,
                "Foo.cs");

        File.WriteAllText(
            subFooPath,
            IndentFixtureSource);

        await FormatIndentFixtureWithResolverForAsync(
            subFooPath);

        Assert.Equal(
            2,
            OneIndentLevelWidth(
                await File.ReadAllTextAsync(
                    subFooPath)));
    }

    [Fact]
    public async Task Qualification_Key_True_Keeps_The_This_Qualifier()
    {
        WriteEditorConfig(
            "root = true\n[*.cs]\ndotnet_style_qualification_for_field = true\n");

        var qualPath
            = WriteQualFixture();

        await FormatWithResolverForAsync(
            qualPath);

        Assert.Contains(
            "this.value",
            await File.ReadAllTextAsync(
                qualPath));
    }

    [Fact]
    public async Task Separate_Groups_Key_Inserts_Blank_Between_Groups()
    {
        WriteEditorConfig(
            "root = true\n[*.cs]\ndotnet_separate_import_directive_groups = true\n");

        var path
            = WriteUsingsFixture();

        await FormatWithResolverForAsync(
            path);

        // Sorted System-first, then a blank between the System group and the Zebra group.
        Assert.Contains(
            "using System;\n\nusing Zebra;",
            await File.ReadAllTextAsync(
                path));
    }

    [Fact]
    public async Task Sort_System_First_Disabled_Sorts_System_Alphabetically()
    {
        WriteEditorConfig(
            "root = true\n[*.cs]\ndotnet_sort_system_directives_first = false\n");

        var orderPath
            = Path.Combine(
                _tempDir,
                "Order.cs");

        File.WriteAllText(
            orderPath,
            "using System;\nusing Microsoft.X;\n\nnamespace Demo;\n\npublic class O { }\n");

        await FormatWithResolverForAsync(
            orderPath);

        var text
            = await File.ReadAllTextAsync(
                orderPath);

        Assert.True(
            text
                .IndexOf(
                    "using Microsoft.X;",
                    StringComparison.Ordinal)
                < text
                    .IndexOf(
                        "using System;",
                        StringComparison.Ordinal),
            "with sort_system_first = false, Microsoft sorts before System");
    }

    private void WriteEditorConfig(
        string content)
        => File.WriteAllText(
            Path.Combine(
                _tempDir,
                ".editorconfig"),
            content);

    [Fact]
    public async Task Without_Editorconfig_Output_Is_Lf_With_One_Final_Newline_And_Canonical_Bom()
    {
        // Baseline for the serialization keys: with no key csf writes LF, exactly one trailing
        // newline and a BOM (utf-8-bom is the canonical encoding for `.cs`, see
        // SourceEncodingPolicy). The override cases are measured against this.
        var path
            = WriteWhitespaceFixture();

        await FormatWhitespaceFixtureAsync(
            path);

        var bytes
            = await File.ReadAllBytesAsync(
                path);

        Assert.Equal(
            new byte[]
            {
                0xEF,
                0xBB,
                0xBF,
            },
            bytes[..3]);

        var text
            = await File.ReadAllTextAsync(
                path);

        Assert.DoesNotContain(
            '\r',
            text);

        Assert.EndsWith(
            "\n",
            text);

        Assert.False(
            text
                .EndsWith(
                    "\n\n",
                    StringComparison.Ordinal),
            "the default output ends with exactly one final newline");
    }

    private string WriteWhitespaceFixture()
    {
        var path
            = Path.Combine(
                _tempDir,
                "Whitespace.cs");

        File.WriteAllText(
            path,
            IndentFixtureSource);

        return path;
    }

    // Formats one already-written file in file-only mode, as a --no-workspace run does.
    private static async Task<FormatResult> FormatWhitespaceFixtureAsync(
        string path)
    {
        var csfConfigResolver
            = CsfConfigResolver.ForScope(
                [
                    path,
                ]);

        FormatRunner formatRunner
            = new(
                resolver: csfConfigResolver);

        var formatResult
            = await formatRunner
                .FormatAsync(
                    checkOnly: false,
                    path: path,
                    useWorkspace: false);

        Assert.NotEqual(
            FormatStatus.Errored,
            formatResult.Status);

        return formatResult;
    }

    [Fact]
    public async Task Without_The_Disable_Members_Are_Reordered()
    {
        // No .editorconfig: the defaults reorder members and the field moves ahead of the method,
        // so the disable above is what kept the source order.
        var barPath
            = WriteMethodBeforeField();

        await FormatFileOnlyWithResolverForAsync(
            barPath);

        Assert.False(
            MembersStayInSourceOrder(
                await File.ReadAllTextAsync(
                    barPath)));
    }

    private string WriteMethodBeforeField()
    {
        var barPath
            = Path.Combine(
                _tempDir,
                "Bar.cs");

        File.WriteAllText(
            barPath,
            MethodBeforeFieldSource);

        return barPath;
    }

    // File-only mode (useWorkspace: false), mirroring Program's wiring: the run-level
    // member-reorder flag is computed from the resolver and passed to FormatRunner. The
    // syntactic MemberReorderRewriter needs no model, so no workspace/pre-pass is involved.
    private static async Task FormatFileOnlyWithResolverForAsync(
        string barPath)
    {
        var csfConfigResolver
            = CsfConfigResolver.ForScope(
                [
                    barPath,
                ]);

        var memberReorderEnabled
            = csfConfigResolver
                .For(
                    Path.GetFullPath(
                        barPath))
                .ReorderMembers;

        FormatRunner formatRunner
            = new(
                memberReorderEnabled: memberReorderEnabled,
                resolver: csfConfigResolver);

        var formatResult
            = await formatRunner
                .FormatAsync(
                    checkOnly: false,
                    path: barPath,
                    useWorkspace: false);

        Assert.NotEqual(
            FormatStatus.Errored,
            formatResult.Status);
    }

    // Source order is Method-before-Field; the reorder hoists Field ahead of Method.
    // True when the source order survived (no reorder).
    private static bool MembersStayInSourceOrder(
        string formatted)
        => formatted
            .IndexOf(
                "Method",
                StringComparison.Ordinal)
        < formatted
            .IndexOf(
                "Field",
                StringComparison.Ordinal);

    [Fact]
    public async Task Without_The_Disable_The_Unused_Using_Is_Removed()
    {
        // No .editorconfig: the defaults run the rule and the unused using goes, so the disable
        // above is what kept it.
        var fooPath
            = WriteFoo();

        await FormatWithResolverForAsync(
            fooPath);

        Assert.DoesNotContain(
            UnusedUsingLine,
            await File.ReadAllTextAsync(
                fooPath));
    }

    private string WriteFoo()
    {
        var fooPath
            = Path.Combine(
                _tempDir,
                "Foo.cs");

        File.WriteAllText(
            fooPath,
            "using System.Text;\n\nnamespace Demo;\n\npublic class Foo\n{\n    public int Value { get; set; }\n}\n");

        return fooPath;
    }

    [Fact]
    public async Task Without_The_Editorconfig_Indentation_Is_Four_Spaces()
    {
        // No .editorconfig: the default indent is four spaces, so indent_size = 2 above is what
        // produced two.
        var bazPath
            = WriteIndentFixture();

        await FormatIndentFixtureWithResolverForAsync(
            bazPath);

        Assert.Equal(
            4,
            OneIndentLevelWidth(
                await File.ReadAllTextAsync(
                    bazPath)));
    }

    private string WriteIndentFixture()
    {
        var bazPath
            = Path.Combine(
                _tempDir,
                "Baz.cs");

        File.WriteAllText(
            bazPath,
            IndentFixtureSource);

        return bazPath;
    }

    private static async Task FormatIndentFixtureWithResolverForAsync(
        string bazPath)
    {
        var csfConfigResolver
            = CsfConfigResolver.ForScope(
                [
                    bazPath,
                ]);

        // useWorkspace: false — indent threading needs no semantic model, mirroring how a
        // --no-workspace run resolves each file's whitespace and builds its DocRenderer.
        FormatRunner formatRunner
            = new(
                resolver: csfConfigResolver);

        var formatResult
            = await formatRunner
                .FormatAsync(
                    checkOnly: false,
                    path: bazPath,
                    useWorkspace: false);

        Assert.NotEqual(
            FormatStatus.Errored,
            formatResult.Status);
    }

    // The fixture's least-indented non-blank line sits exactly one level in, so the smallest
    // leading-space count is the configured indent width, however deep the statements nest.
    private static int OneIndentLevelWidth(
        string formatted)
        => formatted
            .Split(
                '\n')
            .Select(
                line => line.Length
                    - line
                        .TrimStart(
                            ' ')
                        .Length)
            .Where(
                leadingSpaces => leadingSpaces > 0)
            .Min();

    [Fact]
    public async Task Without_The_Key_The_This_Qualifier_Is_Stripped()
    {
        // No .editorconfig: the defaults strip `this.`, so the key above is what kept it.
        var qualPath
            = WriteQualFixture();

        await FormatWithResolverForAsync(
            qualPath);

        Assert.DoesNotContain(
            "this.value",
            await File.ReadAllTextAsync(
                qualPath));
    }

    private string WriteQualFixture()
    {
        var qualPath
            = Path.Combine(
                _tempDir,
                "Qual.cs");

        File.WriteAllText(
            qualPath,
            ThisQualifierSource);

        return qualPath;
    }

    [Fact]
    public async Task Without_The_Separate_Key_Usings_Have_No_Blank()
    {
        var path
            = WriteUsingsFixture();

        await FormatWithResolverForAsync(
            path);

        Assert.Contains(
            "using System;\nusing Zebra;",
            await File.ReadAllTextAsync(
                path));
    }

    private string WriteUsingsFixture()
    {
        var usingsPath
            = Path.Combine(
                _tempDir,
                "Usings.cs");

        File.WriteAllText(
            usingsPath,
            TwoGroupUsingsSource);

        return usingsPath;
    }

    private static async Task FormatWithResolverForAsync(
        string fooPath)
    {
        var csfConfigResolver
            = CsfConfigResolver.ForScope(
                [
                    fooPath,
                ]);

        FormatRunner formatRunner
            = new(
                resolver: csfConfigResolver);

        var formatResult
            = await formatRunner
                .FormatAsync(
                    checkOnly: false,
                    path: fooPath,
                    useWorkspace: true);

        Assert.NotEqual(
            FormatStatus.Errored,
            formatResult.Status);
    }
}
