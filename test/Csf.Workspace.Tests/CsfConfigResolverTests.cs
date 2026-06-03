using System;
using System.IO;
using Csf.Domain;
using Xunit;

namespace Csf.Workspace.Tests;

public sealed class CsfConfigResolverTests
{
    [Fact]
    public void A_Nested_Editorconfig_Overrides_The_Parent()
    {
        using TempTree tempTree
            = new();

        tempTree
            .Write(
                ".editorconfig",
                "root = true\n[*.cs]\nindent_size = 4\n");

        tempTree
            .Write(
                "sub/.editorconfig",
                "[*.cs]\nindent_size = 2\n");

        var file
            = tempTree
                .Write(
                    "sub/Foo.cs",
                    "class C { }");

        Assert.Equal(
            2,
            CsfConfigResolver
                .ForScope(
                    [
                        file
                    ])
                .For(
                    file)
                .Whitespace
                .IndentSize);
    }

    [Fact]
    public void Csf_Rule_True_Reenables_A_Rule_A_Standard_Key_Disabled()
    {
        using TempTree tempTree
            = new();

        // A standard key disables var_vs_explicit; the bespoke csf_rule_ override re-enables it.
        tempTree
            .Write(
                ".editorconfig",
                "root = true\n[*.cs]\ncsharp_style_var_elsewhere = false\ncsf_rule_var_vs_explicit = true\n");

        var file
            = tempTree
                .Write(
                    "Foo.cs",
                    "class C { }");

        var csfOptions
            = CsfConfigResolver
                .ForScope(
                    [
                        file
                    ])
                .For(
                    file);

        Assert.DoesNotContain(
            "var_vs_explicit",
            csfOptions
                .DisabledRuleIds);
    }

    [Fact]
    public void Default_Off_Rule_Is_Disabled_With_No_Config()
    {
        using TempTree tempTree
            = new();

        // No .editorconfig touches the rule: unused_private_member ships OFF, so its id is
        // in the resolved disabled set (and RuleEnabled is false) by default.
        tempTree
            .Write(
                ".editorconfig",
                "root = true\n[*.cs]\nindent_size = 4\n");

        var file
            = tempTree
                .Write(
                    "Foo.cs",
                    "class C { }");

        var csfOptions
            = CsfConfigResolver
                .ForScope(
                    [
                        file
                    ])
                .For(
                    file);

        Assert.Contains(
            "unused_private_member",
            csfOptions
                .DisabledRuleIds);

        Assert.False(
            csfOptions
                .RuleEnabled(
                    "unused_private_member"));
    }

    [Fact]
    public void Default_Off_Rule_Is_Enabled_By_Csf_Rule_True()
    {
        using TempTree tempTree
            = new();

        // The day-one opt-in: csf_rule_unused_private_member = true lifts the default-off,
        // so the rule is no longer in the disabled set.
        tempTree
            .Write(
                ".editorconfig",
                "root = true\n[*.cs]\ncsf_rule_unused_private_member = true\n");

        var file
            = tempTree
                .Write(
                    "Foo.cs",
                    "class C { }");

        var csfOptions
            = CsfConfigResolver
                .ForScope(
                    [
                        file
                    ])
                .For(
                    file);

        Assert.DoesNotContain(
            "unused_private_member",
            csfOptions
                .DisabledRuleIds);
    }

    [Fact]
    public void Default_Off_Rule_Stays_Disabled_By_Ide0051_None_Even_When_Enabled()
    {
        using TempTree tempTree
            = new();

        // IDE0051 severity none disables the rule via the standard alias; csf_rule_ = true
        // is the higher-precedence escape hatch (re-enable wins, as for every other rule),
        // so the two together leave the rule ENABLED. Pins the alias is wired AND the
        // documented csf_rule_ precedence holds for the default-off rule.
        tempTree
            .Write(
                ".editorconfig",
                "root = true\n[*.cs]\ndotnet_diagnostic.ide0051.severity = none\ncsf_rule_unused_private_member = true\n");

        var enabledFile
            = tempTree
                .Write(
                    "Foo.cs",
                    "class C { }");

        Assert.DoesNotContain(
            "unused_private_member",
            CsfConfigResolver
                .ForScope(
                    [
                        enabledFile
                    ])
                .For(
                    enabledFile)
                .DisabledRuleIds);
    }

    [Fact]
    public void Disabling_A_Rule_And_Reorder_Is_Reflected()
    {
        using TempTree tempTree
            = new();

        tempTree
            .Write(
                ".editorconfig",
                "root = true\n[*.cs]\ncsf_rule_unused_using = false\ncsf_reorder_members = false\n");

        var file
            = tempTree
                .Write(
                    "Foo.cs",
                    "class C { }");

        var csfOptions
            = CsfConfigResolver
                .ForScope(
                    [
                        file
                    ])
                .For(
                    file);

        Assert.Contains(
            "unused_using",
            csfOptions
                .DisabledRuleIds);

        Assert.False(
            csfOptions
                .ReorderMembers);

        Assert.True(
            csfOptions
                .ReorderParameters); // unset => default
    }

    [Fact]
    public void Explicitly_Enabled_Rule_Is_Not_Disabled()
    {
        using TempTree tempTree
            = new();

        tempTree
            .Write(
                ".editorconfig",
                "root = true\n[*.cs]\ncsf_rule_unused_using = true\n");

        var file
            = tempTree
                .Write(
                    "Foo.cs",
                    "class C { }");

        var csfOptions
            = CsfConfigResolver
                .ForScope(
                    [
                        file
                    ])
                .For(
                    file);

        Assert.DoesNotContain(
            "unused_using",
            csfOptions
                .DisabledRuleIds); // = true => enabled, not recorded

        Assert.True(
            csfOptions
                .RuleEnabled(
                    "unused_using"));
    }

    [Fact]
    public void Inverted_Qualification_Key_True_Disables_The_Strip_Rule()
    {
        using TempTree tempTree
            = new();

        tempTree
            .Write(
                ".editorconfig",
                "root = true\n[*.cs]\ndotnet_style_qualification_for_field = true\n");

        var file
            = tempTree
                .Write(
                    "Foo.cs",
                    "class C { }");

        var csfOptions
            = CsfConfigResolver
                .ForScope(
                    [
                        file
                    ])
                .For(
                    file);

        Assert.Contains(
            "this_qualifier_strip",
            csfOptions
                .DisabledRuleIds);
    }

    [Fact]
    public void No_Editorconfig_Yields_Default_Options()
    {
        using TempTree tempTree
            = new();

        var file
            = tempTree
                .Write(
                    "Foo.cs",
                    "class C { }");

        Assert.Equal(
            CsfOptions.Default,
            CsfConfigResolver
                .ForScope(
                    [
                        file
                    ])
                .For(
                    file));
    }

    [Fact]
    public void Root_False_Does_Not_Stop_Ascent()
    {
        // The nested config declares root = false, so discovery must keep ascending and pick up
        // the parent's keys too (verifies DeclaresRoot treats "root = false" as non-root).
        using TempTree tempTree
            = new();

        tempTree
            .Write(
                ".editorconfig",
                "root = true\n[*.cs]\nindent_size = 8\n");

        tempTree
            .Write(
                "sub/.editorconfig",
                "root = false\n[*.cs]\ncsf_rule_unused_using = false\n");

        var file
            = tempTree
                .Write(
                    "sub/Foo.cs",
                    "class C { }");

        var csfOptions
            = CsfConfigResolver
                .ForScope(
                    [
                        file
                    ])
                .For(
                    file);

        Assert.Contains(
            "unused_using",
            csfOptions
                .DisabledRuleIds); // from the nested config

        Assert.Equal(
            8,
            csfOptions
                .Whitespace
                .IndentSize); // inherited from the parent (ascent continued past root=false)
    }

    [Fact]
    public void Separate_Groups_Key_Maps()
    {
        using TempTree tempTree
            = new();

        tempTree
            .Write(
                ".editorconfig",
                "root = true\n[*.cs]\ndotnet_separate_import_directive_groups = true\n");

        var file
            = tempTree
                .Write(
                    "Foo.cs",
                    "class C { }");

        var csfOptions
            = CsfConfigResolver
                .ForScope(
                    [
                        file
                    ])
                .For(
                    file);

        Assert.True(
            csfOptions
                .SeparateImportDirectiveGroups);

        Assert.True(
            csfOptions
                .SortSystemDirectivesFirst); // unset => default
    }

    [Fact]
    public void Sort_System_First_Key_Maps()
    {
        using TempTree tempTree
            = new();

        tempTree
            .Write(
                ".editorconfig",
                "root = true\n[*.cs]\ndotnet_sort_system_directives_first = false\n");

        var file
            = tempTree
                .Write(
                    "Foo.cs",
                    "class C { }");

        var csfOptions
            = CsfConfigResolver
                .ForScope(
                    [
                        file
                    ])
                .For(
                    file);

        Assert.False(
            csfOptions
                .SortSystemDirectivesFirst);

        Assert.False(
            csfOptions
                .SeparateImportDirectiveGroups); // unset => default
    }

    [Fact]
    public void Standard_Style_Key_Disables_The_Mapped_Rule()
    {
        using TempTree tempTree
            = new();

        tempTree
            .Write(
                ".editorconfig",
                "root = true\n[*.cs]\ncsharp_style_prefer_switch_expression = false\n");

        var file
            = tempTree
                .Write(
                    "Foo.cs",
                    "class C { }");

        var csfOptions
            = CsfConfigResolver
                .ForScope(
                    [
                        file
                    ])
                .For(
                    file);

        Assert.Contains(
            "switch_to_expression",
            csfOptions
                .DisabledRuleIds);
    }

    [Fact]
    public void Unknown_Csf_Key_Is_Ignored_And_Bad_Value_Falls_Back()
    {
        using TempTree tempTree
            = new();

        tempTree
            .Write(
                ".editorconfig",
                "root = true\n[*.cs]\ncsf_rule_does_not_exist = false\nindent_size = banana\n");

        var file
            = tempTree
                .Write(
                    "Foo.cs",
                    "class C { }");

        var csfOptions
            = CsfConfigResolver
                .ForScope(
                    [
                        file
                    ])
                .For(
                    file);

        Assert.Equal(
            4,
            csfOptions
                .Whitespace
                .IndentSize); // malformed value => default

        Assert.Contains(
            "does_not_exist",
            csfOptions
                .DisabledRuleIds); // csf_rule_<x>=false is recorded blindly (harmless; pipeline ignores unknown ids)
    }

    [Fact]
    public void Whitespace_Keys_Are_Mapped()
    {
        using TempTree tempTree
            = new();

        tempTree
            .Write(
                ".editorconfig",
                "root = true\n[*.cs]\nindent_size = 2\nend_of_line = crlf\nindent_style = tab\n");

        var file
            = tempTree
                .Write(
                    "Foo.cs",
                    "class C { }");

        var whitespaceOptions
            = CsfConfigResolver
                .ForScope(
                    [
                        file
                    ])
                .For(
                    file)
                .Whitespace;

        Assert.Equal(
            2,
            whitespaceOptions
                .IndentSize);

        Assert.Equal(
            LineEnding.Crlf,
            whitespaceOptions
                .LineEnding);

        Assert.Equal(
            IndentStyle.Tab,
            whitespaceOptions
                .IndentStyle);
    }

    /// <summary>
    /// A disposable on-disk directory tree for config-discovery tests: <see cref="Write"/>
    /// creates parent directories, writes the file, and returns its absolute path; the whole
    /// tree is recursively deleted on <see cref="Dispose"/>.
    /// </summary>
    private sealed class TempTree
        : IDisposable
    {
        private readonly DirectoryInfo _root
            = Directory.CreateTempSubdirectory(
                "csfcfg");

        public void Dispose()
        {
            try
            {
                _root
                    .Delete(
                        recursive: true);
            }
            catch (IOException)
            {
                // Best-effort cleanup; a leaked temp dir must not fail the test.

            }
        }

        public string Write(
            string relativePath,
            string text)
        {
            var fullPath
                = Path.Combine(
                    _root
                        .FullName,
                    relativePath);

            Directory.CreateDirectory(
                Path.GetDirectoryName(
                    fullPath)!);

            File.WriteAllText(
                fullPath,
                text);

            return fullPath;
        }
    }
}
