using System;
using System.Collections.Generic;
using Xunit;

namespace Csf.Domain.Tests;

public sealed class StyleKeyAliasesTests
{
    [Fact]
    public void Absent_Keys_Disable_Nothing()
        => Assert.Empty(DisabledFrom());

    private static IReadOnlySet<string> DisabledFrom(
        params (string Key, string Value)[] keys)
    {
        Dictionary<string, string> resolvedKeys
            = new(
                StringComparer.Ordinal);

        foreach (var(key, value) in keys)
        {
            resolvedKeys[key]
                = value;
        }

        return StyleKeyAliases.DisabledRulesFrom(
            resolvedKeys);
    }

    [Fact]
    public void All_Var_Contexts_On_Keeps_The_Var_Rule_Enabled()
        => Assert.DoesNotContain("var_vs_explicit", DisabledFrom(("csharp_style_var_elsewhere", "true"), ("csharp_style_var_for_built_in_types", "true"), ("csharp_style_var_when_type_is_apparent", "true")));

    [Fact]
    public void Any_Var_Context_Off_Disables_The_Var_Rule()
        => Assert.Contains("var_vs_explicit", DisabledFrom(("csharp_style_var_elsewhere", "true"), ("csharp_style_var_for_built_in_types", "false"), ("csharp_style_var_when_type_is_apparent", "true")));

    [Fact]
    public void Compound_Assignment_Key_False_Disables_Rule()
        => Assert.Contains("compound_assignment", DisabledFrom(("dotnet_style_prefer_compound_assignment", "false")));

    [Fact]
    public void Diagnostic_Severity_Is_Case_Insensitive()
        => Assert.Contains("switch_to_expression", DisabledFrom(("dotnet_diagnostic.ide0066.severity", "NONE")));

    [Theory]
    [InlineData(
        "dotnet_diagnostic.ide0003.severity",
        "this_qualifier_strip")]
    [InlineData(
        "dotnet_diagnostic.ide0004.severity",
        "redundant_cast")]
    [InlineData(
        "dotnet_diagnostic.ide0005.severity",
        "unused_using")]
    [InlineData(
        "dotnet_diagnostic.ide0007.severity",
        "var_vs_explicit")]
    [InlineData(
        "dotnet_diagnostic.ide0034.severity",
        "target_typed_default")]
    [InlineData(
        "dotnet_diagnostic.ide0054.severity",
        "compound_assignment")]
    [InlineData(
        "dotnet_diagnostic.ide0066.severity",
        "switch_to_expression")]
    [InlineData(
        "dotnet_diagnostic.ide0090.severity",
        "target_typed_new")]
    public void Diagnostic_Severity_None_Disables_The_Mapped_Rule(
        string severityKey,
        string ruleId)
        => Assert.Contains(ruleId, DisabledFrom((severityKey, "none")));

    [Fact]
    public void Diagnostic_Severity_Silent_Disables()
        => Assert.Contains("redundant_cast", DisabledFrom(("dotnet_diagnostic.ide0004.severity", "silent")));

    [Fact]
    public void Diagnostic_Severity_Warning_Does_Not_Disable()
        => Assert.DoesNotContain("unused_using", DisabledFrom(("dotnet_diagnostic.ide0005.severity", "warning")));

    [Fact]
    public void Inverted_Qualification_Key_False_Keeps_Strip_Enabled()
        => Assert.DoesNotContain("this_qualifier_strip", DisabledFrom(("dotnet_style_qualification_for_field", "false")));

    [Fact]
    public void Inverted_Qualification_Key_True_Disables_Strip()
        => Assert.Contains("this_qualifier_strip", DisabledFrom(("dotnet_style_qualification_for_field", "true")));

    [Fact]
    public void Malformed_Value_Is_Neutral()
        => Assert.Empty(DisabledFrom(("csharp_style_prefer_switch_expression", "banana")));

    [Fact]
    public void Severity_None_Disables_Regardless_Of_Value()
        => Assert.Contains("switch_to_expression", DisabledFrom(("csharp_style_prefer_switch_expression", "true:none")));

    [Fact]
    public void Severity_Silent_Disables_Regardless_Of_Value()
        => Assert.Contains("var_vs_explicit", DisabledFrom(("csharp_style_var_elsewhere", "true:silent")));

    [Fact]
    public void Severity_Suggestion_Does_Not_Disable_A_True_Key()
        => Assert.DoesNotContain("switch_to_expression", DisabledFrom(("csharp_style_prefer_switch_expression", "true:suggestion")));

    [Fact]
    public void Target_Typed_Default_Key_False_Disables_Rule()
        => Assert.Contains("target_typed_default", DisabledFrom(("csharp_prefer_simple_default_expression", "false")));

    [Fact]
    public void Target_Typed_New_Key_False_Disables_Rule()
        => Assert.Contains("target_typed_new", DisabledFrom(("csharp_style_implicit_object_creation_when_type_is_apparent", "false")));

    [Fact]
    public void True_Aligned_Key_False_Disables_Rule()
        => Assert.Contains("switch_to_expression", DisabledFrom(("csharp_style_prefer_switch_expression", "false")));

    [Fact]
    public void True_Aligned_Key_True_Keeps_Rule_Enabled()
        => Assert.DoesNotContain("switch_to_expression", DisabledFrom(("csharp_style_prefer_switch_expression", "true")));

    [Fact]
    public void Unknown_Key_Is_Ignored()
        => Assert.Empty(DisabledFrom(("some_other_key", "false")));

    [Fact]
    public void Unmapped_Diagnostic_Id_Disables_Nothing()
        => Assert.Empty(DisabledFrom(("dotnet_diagnostic.ide9999.severity", "none")));

    [Fact]
    public void Uppercase_Value_Is_Parsed_Case_Insensitively()
        => Assert.Contains("switch_to_expression", DisabledFrom(("csharp_style_prefer_switch_expression", "FALSE")));
}
