using Xunit;

namespace Csf.Domain.Tests;

public sealed class StyleKeyAliasesTests
{
    [Fact]
    public void Absent_Keys_Disable_Nothing()
        => Assert
            .Empty(
                DisabledFrom());

    [Fact]
    public void Accessibility_Modifiers_Always_With_Warning_Keeps_Explicit_Access_Enabled()
        => Assert
            .DoesNotContain(
                "explicit_access",
                DisabledFrom(
                    (
                        "dotnet_style_require_accessibility_modifiers",
                        "always:warning")));

    [Fact]
    public void Accessibility_Modifiers_For_Non_Interface_Members_With_Warning_Keeps_Explicit_Access_Enabled()
        => Assert
            .DoesNotContain(
                "explicit_access",
                DisabledFrom(
                    (
                        "dotnet_style_require_accessibility_modifiers",
                        "for_non_interface_members:warning")));

    [Fact]
    public void Accessibility_Modifiers_Never_With_Severity_None_Is_Neutral()
        => Assert
            .DoesNotContain(
                "explicit_access",
                DisabledFrom(
                    (
                        "dotnet_style_require_accessibility_modifiers",
                        "never:none")));

    // D5 — dotnet_style_require_accessibility_modifiers → explicit_access
    [Fact]
    public void Accessibility_Modifiers_Never_With_Warning_Disables_Explicit_Access()
        => Assert
            .Contains(
                "explicit_access",
                DisabledFrom(
                    (
                        "dotnet_style_require_accessibility_modifiers",
                        "never:warning")));

    [Fact]
    public void Accessibility_Modifiers_Omit_If_Default_With_Severity_None_Is_Neutral()
        => Assert
            .DoesNotContain(
                "explicit_access",
                DisabledFrom(
                    (
                        "dotnet_style_require_accessibility_modifiers",
                        "omit_if_default:none")));

    [Fact]
    public void Accessibility_Modifiers_Omit_If_Default_With_Warning_Disables_Explicit_Access()
        => Assert
            .Contains(
                "explicit_access",
                DisabledFrom(
                    (
                        "dotnet_style_require_accessibility_modifiers",
                        "omit_if_default:warning")));

    [Fact]
    public void Accessibility_Modifiers_Value_Is_Case_Insensitive()
        => Assert
            .Contains(
                "explicit_access",
                DisabledFrom(
                    (
                        "dotnet_style_require_accessibility_modifiers",
                        "NEVER:warning")));

    [Fact]
    public void All_Var_Contexts_On_Keeps_The_Var_Rule_Enabled()
        => Assert
            .DoesNotContain(
                "var_vs_explicit",
                DisabledFrom(
                    (
                        "csharp_style_var_elsewhere",
                        "true"),
                    (
                        "csharp_style_var_for_built_in_types",
                        "true"),
                    (
                        "csharp_style_var_when_type_is_apparent",
                        "true")));

    [Fact]
    public void Any_Parens_Key_Always_For_Clarity_Disables_Strip_Redundant_Parens()
        => Assert
            .Contains(
                "strip_redundant_parens",
                DisabledFrom(
                    (
                        "dotnet_style_parentheses_in_arithmetic_binary_operators",
                        "never_if_unnecessary"),
                    (
                        "dotnet_style_parentheses_in_other_binary_operators",
                        "always_for_clarity:suggestion"),
                    (
                        "dotnet_style_parentheses_in_other_operators",
                        "never_if_unnecessary"),
                    (
                        "dotnet_style_parentheses_in_relational_binary_operators",
                        "never_if_unnecessary")));

    [Fact]
    public void Any_Var_Context_Off_Disables_The_Var_Rule()
        => Assert
            .Contains(
                "var_vs_explicit",
                DisabledFrom(
                    (
                        "csharp_style_var_elsewhere",
                        "true"),
                    (
                        "csharp_style_var_for_built_in_types",
                        "false"),
                    (
                        "csharp_style_var_when_type_is_apparent",
                        "true")));

    [Fact]
    public void Compound_Assignment_Key_False_Disables_Rule()
        => Assert
            .Contains(
                "compound_assignment",
                DisabledFrom(
                    (
                        "dotnet_style_prefer_compound_assignment",
                        "false")));

    [Fact]
    public void Diagnostic_Severity_Is_Case_Insensitive()
        => Assert
            .Contains(
                "switch_to_expression",
                DisabledFrom(
                    (
                        "dotnet_diagnostic.ide0066.severity",
                        "NONE")));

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
        "dotnet_diagnostic.ide0051.severity",
        "unused_private_member")]
    [InlineData(
        "dotnet_diagnostic.ide0066.severity",
        "switch_to_expression")]
    [InlineData(
        "dotnet_diagnostic.ide0074.severity",
        "compound_assignment")]
    [InlineData(
        "dotnet_diagnostic.ide0090.severity",
        "target_typed_new")]
    public void Diagnostic_Severity_None_Disables_The_Mapped_Rule(
        string severityKey,
        string ruleId)
        => Assert
            .Contains(
                ruleId,
                DisabledFrom(
                    (
                        severityKey,
                        "none")));

    [Theory]
    [InlineData(
        "dotnet_diagnostic.ide0004.severity",
        "redundant_cast")]
    [InlineData(
        "dotnet_diagnostic.ide0074.severity",
        "compound_assignment")]
    public void Diagnostic_Severity_Silent_Disables_The_Mapped_Rule(
        string severityKey,
        string ruleId)
        => Assert
            .Contains(
                ruleId,
                DisabledFrom(
                    (
                        severityKey,
                        "silent")));

    [Fact]
    public void Diagnostic_Severity_Warning_Does_Not_Disable()
        => Assert
            .DoesNotContain(
                "unused_using",
                DisabledFrom(
                    (
                        "dotnet_diagnostic.ide0005.severity",
                        "warning")));

    // D3 — dotnet_diagnostic.ide0074.severity folded into Diagnostic_Severity_None/Silent_Disables_The_Mapped_Rule theories above
    [Fact]
    public void Ide0074_Severity_Warning_Does_Not_Disable_Compound_Assignment()
        => Assert
            .DoesNotContain(
                "compound_assignment",
                DisabledFrom(
                    (
                        "dotnet_diagnostic.ide0074.severity",
                        "warning")));

    [Fact]
    public void Inverted_Qualification_Key_False_Keeps_Strip_Enabled()
        => Assert
            .DoesNotContain(
                "this_qualifier_strip",
                DisabledFrom(
                    (
                        "dotnet_style_qualification_for_field",
                        "false")));

    [Fact]
    public void Inverted_Qualification_Key_True_Disables_Strip()
        => Assert
            .Contains(
                "this_qualifier_strip",
                DisabledFrom(
                    (
                        "dotnet_style_qualification_for_field",
                        "true")));

    [Fact]
    public void Malformed_Value_Is_Neutral()
        => Assert
            .Empty(
                DisabledFrom(
                    (
                        "csharp_style_prefer_switch_expression",
                        "banana")));

    [Fact]
    public void Modifier_Order_Absent_Key_Is_Neutral()
        => Assert
            .DoesNotContain(
                "modifier_order",
                DisabledFrom());

    [Fact]
    public void Modifier_Order_Anything_With_Severity_None_Disables_Rule()
        => Assert
            .Contains(
                "modifier_order",
                DisabledFrom(
                    (
                        "csharp_preferred_modifier_order",
                        "public, private:none")));

    [Fact]
    public void Modifier_Order_Anything_With_Severity_Silent_Disables_Rule()
        => Assert
            .Contains(
                "modifier_order",
                DisabledFrom(
                    (
                        "csharp_preferred_modifier_order",
                        "public, private:silent")));

    [Fact]
    public void Modifier_Order_Csf_Order_Plus_A_Modifier_Csf_Does_Not_Sort_Keeps_Rule_Enabled()
        => Assert
            .DoesNotContain(
                "modifier_order",
                DisabledFrom(
                    (
                        "csharp_preferred_modifier_order",
                        """public, internal, protected, private, virtual, extern, override, abstract, new, static, async, sealed, unsafe, volatile, readonly, file, required, partial""")));

    [Fact]
    public void Modifier_Order_Default_Order_Case_Insensitive_Keeps_Rule_Enabled()
        => Assert
            .DoesNotContain(
                "modifier_order",
                DisabledFrom(
                    (
                        "csharp_preferred_modifier_order",
                        """PUBLIC, INTERNAL, PROTECTED, PRIVATE, VIRTUAL, EXTERN, OVERRIDE, ABSTRACT, NEW, STATIC, ASYNC, SEALED, UNSAFE, VOLATILE, READONLY, FILE, REQUIRED""")));

    [Fact]
    public void Modifier_Order_Default_Order_Compact_Whitespace_Keeps_Rule_Enabled()
        => Assert
            .DoesNotContain(
                "modifier_order",
                DisabledFrom(
                    (
                        "csharp_preferred_modifier_order",
                        """public,internal,protected,private,virtual,extern,override,abstract,new,static,async,sealed,unsafe,volatile,readonly,file,required""")));

    // D4 — csharp_preferred_modifier_order → modifier_order
    [Fact]
    public void Modifier_Order_Default_Order_With_Warning_Keeps_Rule_Enabled()
        => Assert
            .DoesNotContain(
                "modifier_order",
                DisabledFrom(
                    (
                        "csharp_preferred_modifier_order",
                        """public, internal, protected, private, virtual, extern, override, abstract, new, static, async, sealed, unsafe, volatile, readonly, file, required:warning""")));

    [Fact]
    public void Modifier_Order_Different_Order_With_Warning_Disables_Rule()
        => Assert
            .Contains(
                "modifier_order",
                DisabledFrom(
                    (
                        "csharp_preferred_modifier_order",
                        """static, public, private, protected, internal, virtual, extern, override, abstract, new, async, sealed, unsafe, volatile, readonly, file, required:warning""")));

    [Fact]
    public void Modifier_Order_Empty_List_Is_Neutral()
        => Assert
            .DoesNotContain(
                "modifier_order",
                DisabledFrom(
                    (
                        "csharp_preferred_modifier_order",
                        "")));

    // A modifier the list leaves out ranks after every listed one (as Roslyn's IDE0036 reads it), so
    // csf's first twelve modifiers are a list csf's own order already satisfies.
    [Fact]
    public void Modifier_Order_Prefix_Of_Csf_Order_Keeps_Rule_Enabled()
        => Assert
            .DoesNotContain(
                "modifier_order",
                DisabledFrom(
                    (
                        "csharp_preferred_modifier_order",
                        """public, internal, protected, private, virtual, extern, override, abstract, new, static, async, sealed:warning""")));

    // `internal` and `protected` are left out, so they rank after `private`: csf's order puts them
    // before it.
    [Fact]
    public void Modifier_Order_Skipping_A_Modifier_Disables_Rule()
        => Assert
            .Contains(
                "modifier_order",
                DisabledFrom(
                    (
                        "csharp_preferred_modifier_order",
                        """public, private, static""")));

    [Fact]
    public void Modifier_Order_Two_Modifiers_Swapped_Disables_Rule()
        => Assert
            .Contains(
                "modifier_order",
                DisabledFrom(
                    (
                        "csharp_preferred_modifier_order",
                        """public, internal, protected, private, virtual, extern, override, abstract, new, async, static, sealed""")));

    [Theory]
    [InlineData("dotnet_style_parentheses_in_arithmetic_binary_operators")]
    [InlineData("dotnet_style_parentheses_in_other_binary_operators")]
    [InlineData("dotnet_style_parentheses_in_other_operators")]
    [InlineData("dotnet_style_parentheses_in_relational_binary_operators")]
    public void Parens_Always_For_Clarity_Severity_None_Is_Neutral(
        string key)
        => Assert
            .DoesNotContain(
                "strip_redundant_parens",
                DisabledFrom(
                    (
                        key,
                        "always_for_clarity:none")));

    [Theory]
    [InlineData("dotnet_style_parentheses_in_arithmetic_binary_operators")]
    [InlineData("dotnet_style_parentheses_in_other_binary_operators")]
    [InlineData("dotnet_style_parentheses_in_other_operators")]
    [InlineData("dotnet_style_parentheses_in_relational_binary_operators")]
    public void Parens_Always_For_Clarity_Severity_Silent_Is_Neutral(
        string key)
        => Assert
            .DoesNotContain(
                "strip_redundant_parens",
                DisabledFrom(
                    (
                        key,
                        "always_for_clarity:silent")));

    // D1 — dotnet_style_parentheses_in_* (enum-valued) → strip_redundant_parens
    [Theory]
    [InlineData("dotnet_style_parentheses_in_arithmetic_binary_operators")]
    [InlineData("dotnet_style_parentheses_in_other_binary_operators")]
    [InlineData("dotnet_style_parentheses_in_other_operators")]
    [InlineData("dotnet_style_parentheses_in_relational_binary_operators")]
    public void Parens_Always_For_Clarity_With_Warning_Disables_Strip_Redundant_Parens(
        string key)
        => Assert
            .Contains(
                "strip_redundant_parens",
                DisabledFrom(
                    (
                        key,
                        "always_for_clarity:warning")));

    [Theory]
    [InlineData("dotnet_style_parentheses_in_arithmetic_binary_operators")]
    [InlineData("dotnet_style_parentheses_in_other_binary_operators")]
    [InlineData("dotnet_style_parentheses_in_other_operators")]
    [InlineData("dotnet_style_parentheses_in_relational_binary_operators")]
    public void Parens_Always_For_Clarity_Without_Severity_Disables_Strip_Redundant_Parens(
        string key)
        => Assert
            .Contains(
                "strip_redundant_parens",
                DisabledFrom(
                    (
                        key,
                        "always_for_clarity")));

    [Theory]
    [InlineData("dotnet_style_parentheses_in_arithmetic_binary_operators")]
    [InlineData("dotnet_style_parentheses_in_other_binary_operators")]
    [InlineData("dotnet_style_parentheses_in_other_operators")]
    [InlineData("dotnet_style_parentheses_in_relational_binary_operators")]
    public void Parens_Never_If_Unnecessary_Does_Not_Disable_Strip_Redundant_Parens(
        string key)
        => Assert
            .DoesNotContain(
                "strip_redundant_parens",
                DisabledFrom(
                    (
                        key,
                        "never_if_unnecessary:warning")));

    // D2 — csharp_style_prefer_pattern_matching (boolean) → null_check_to_pattern
    [Fact]
    public void Pattern_Matching_Key_False_Disables_Null_Check_To_Pattern()
        => Assert
            .Contains(
                "null_check_to_pattern",
                DisabledFrom(
                    (
                        "csharp_style_prefer_pattern_matching",
                        "false")));

    [Fact]
    public void Pattern_Matching_Key_False_Severity_None_Disables_Via_Severity()
        => Assert
            .Contains(
                "null_check_to_pattern",
                DisabledFrom(
                    (
                        "csharp_style_prefer_pattern_matching",
                        "false:none")));

    [Fact]
    public void Pattern_Matching_Key_True_Keeps_Null_Check_To_Pattern_Enabled()
        => Assert
            .DoesNotContain(
                "null_check_to_pattern",
                DisabledFrom(
                    (
                        "csharp_style_prefer_pattern_matching",
                        "true")));

    [Fact]
    public void Severity_None_Disables_Regardless_Of_Value()
        => Assert
            .Contains(
                "switch_to_expression",
                DisabledFrom(
                    (
                        "csharp_style_prefer_switch_expression",
                        "true:none")));

    [Fact]
    public void Severity_Silent_Disables_Regardless_Of_Value()
        => Assert
            .Contains(
                "var_vs_explicit",
                DisabledFrom(
                    (
                        "csharp_style_var_elsewhere",
                        "true:silent")));

    [Fact]
    public void Severity_Suggestion_Does_Not_Disable_A_True_Key()
        => Assert
            .DoesNotContain(
                "switch_to_expression",
                DisabledFrom(
                    (
                        "csharp_style_prefer_switch_expression",
                        "true:suggestion")));

    [Fact]
    public void Suppressed_Diagnostic_Id_Is_Case_Insensitive()
        => Assert
            .Contains(
                "unused_using",
                StyleKeyAliases
                    .DisabledRulesFromSuppressedDiagnostics(
                        SuppressedDiagnostics(
                            "IDE0005")));

    // FIX 3 — DisabledRulesFromSuppressedDiagnostics maps the bare suppressed-diagnostic ids the
    // resolver pulls from Roslyn's TreeOptions (where dotnet_diagnostic.<id>.severity = none/silent
    // actually lands) through the SAME alias map to rule ids.
    [Fact]
    public void Suppressed_Diagnostic_Ide0005_Disables_Unused_Using()
        => Assert
            .Contains(
                "unused_using",
                StyleKeyAliases
                    .DisabledRulesFromSuppressedDiagnostics(
                        SuppressedDiagnostics(
                            "ide0005")));

    [Fact]
    public void Suppressed_Diagnostic_Ide0051_Disables_Unused_Private_Member()
        => Assert
            .Contains(
                "unused_private_member",
                StyleKeyAliases
                    .DisabledRulesFromSuppressedDiagnostics(
                        SuppressedDiagnostics(
                            "ide0051")));

    [Fact]
    public void Suppressed_Diagnostics_Empty_Disables_Nothing()
        => Assert
            .Empty(
                StyleKeyAliases
                    .DisabledRulesFromSuppressedDiagnostics(
                        SuppressedDiagnostics()));

    [Fact]
    public void Suppressed_Unmapped_Diagnostic_Id_Disables_Nothing()
        => Assert
            .Empty(
                StyleKeyAliases
                    .DisabledRulesFromSuppressedDiagnostics(
                        SuppressedDiagnostics(
                            "ide9999")));

    private static HashSet<string> SuppressedDiagnostics(
        params string[] diagnosticIds)
        => new(
            diagnosticIds,
            StringComparer.Ordinal);

    [Fact]
    public void Target_Typed_Default_Key_False_Disables_Rule()
        => Assert
            .Contains(
                "target_typed_default",
                DisabledFrom(
                    (
                        "csharp_prefer_simple_default_expression",
                        "false")));

    [Fact]
    public void Target_Typed_New_Key_False_Disables_Rule()
        => Assert
            .Contains(
                "target_typed_new",
                DisabledFrom(
                    (
                        "csharp_style_implicit_object_creation_when_type_is_apparent",
                        "false")));

    [Fact]
    public void True_Aligned_Key_False_Disables_Rule()
        => Assert
            .Contains(
                "switch_to_expression",
                DisabledFrom(
                    (
                        "csharp_style_prefer_switch_expression",
                        "false")));

    [Fact]
    public void True_Aligned_Key_True_Keeps_Rule_Enabled()
        => Assert
            .DoesNotContain(
                "switch_to_expression",
                DisabledFrom(
                    (
                        "csharp_style_prefer_switch_expression",
                        "true")));

    [Fact]
    public void Unknown_Key_Is_Ignored()
        => Assert
            .Empty(
                DisabledFrom(
                    (
                        "some_other_key",
                        "false")));

    [Fact]
    public void Unmapped_Diagnostic_Id_Disables_Nothing()
        => Assert
            .Empty(
                DisabledFrom(
                    (
                        "dotnet_diagnostic.ide9999.severity",
                        "none")));

    [Fact]
    public void Uppercase_Enum_Value_Is_Parsed_Case_Insensitively()
        => Assert
            .Contains(
                "strip_redundant_parens",
                DisabledFrom(
                    (
                        "dotnet_style_parentheses_in_arithmetic_binary_operators",
                        "ALWAYS_FOR_CLARITY:warning")));

    [Fact]
    public void Uppercase_Value_Is_Parsed_Case_Insensitively()
        => Assert
            .Contains(
                "switch_to_expression",
                DisabledFrom(
                    (
                        "csharp_style_prefer_switch_expression",
                        "FALSE")));

    private static IReadOnlySet<string> DisabledFrom(
        params (string Key, string Value)[] keys)
    {
        Dictionary<string, string> resolvedKeys
            = new(
                StringComparer.Ordinal);

        foreach (var (key, value) in keys)
        {
            resolvedKeys[key]
                = value;
        }

        return StyleKeyAliases
            .DisabledRulesFrom(
                resolvedKeys);
    }
}
