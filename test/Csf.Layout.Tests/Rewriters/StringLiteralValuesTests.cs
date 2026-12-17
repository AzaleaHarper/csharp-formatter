using Csf.Layout.Rewriters.Semantic;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace Csf.Layout.Tests.Rewriters;

/// <summary>
/// Unit tests for <see cref="StringLiteralValues"/> — the collector of every string literal's
/// VALUE across a set of trees, by which <c>unused_private_member</c> keeps a member that
/// reflection may reach by name. Every literal form must count (regular, verbatim, raw, UTF-8,
/// an attribute argument, an interpolated string with no holes), the value and not the source
/// text must be what is collected, and a string that only resembles a name must not count.
/// </summary>
public sealed class StringLiteralValuesTests
{
    [Fact]
    public void A_Character_Literal_Is_Not_Seen()
    {
        Assert
            .DoesNotContain(
                "S",
                ValuesIn(
                    "class C { char S = 'S'; }"));
    }

    [Fact]
    public void A_Named_Attribute_Argument_Is_Seen()
    {
        // The UnsafeAccessor shape: `Name = "Secret"` is a literal in a named argument.
        Assert
            .Contains(
                "Secret",
                ValuesIn(
                    """class A : System.Attribute { public string Name { get; set; } } class C { [A(Name = "Secret")] void M() { } }"""));
    }

    [Fact]
    public void A_Raw_Literal_Is_Seen()
    {
        Assert
            .Contains(
                "Secret",
                ValuesIn(
                    "class C { string S = \"\"\"Secret\"\"\"; }"));
    }

    [Fact]
    public void A_Regular_Literal_Is_Seen()
    {
        Assert
            .Contains(
                "Secret",
                ValuesIn(
                    """class C { string S = "Secret"; }"""));
    }

    [Fact]
    public void A_Utf8_Literal_Is_Seen()
    {
        Assert
            .Contains(
                "Secret",
                ValuesIn(
                    """class C { System.ReadOnlySpan<byte> S => "Secret"u8; }"""));
    }

    [Fact]
    public void A_Verbatim_Literal_Is_Seen()
    {
        Assert
            .Contains(
                "Secret",
                ValuesIn(
                    """class C { string S = @"Secret"; }"""));
    }

    [Fact]
    public void An_Attribute_Argument_Is_Seen()
    {
        Assert
            .Contains(
                "Secret",
                ValuesIn(
                    """class C { [System.Obsolete("Secret")] void M() { } }"""));
    }

    [Fact]
    public void An_Identifier_Is_Not_Seen()
    {
        // Only literals count: a member NAME in code is a symbol reference, which the usage index
        // handles on its own.
        Assert
            .Empty(
                ValuesIn(
                    "class C { void Secret() { Secret(); } }"));
    }

    [Fact]
    public void An_Interpolated_String_With_A_Hole_Is_Not_Seen()
    {
        // `$"Sec{x}ret"` names nothing: neither its text pieces nor their concatenation.
        var values
            = ValuesIn(
                """class C { string S(int x) => $"Sec{x}ret"; }""");

        Assert
            .DoesNotContain(
                "Sec",
                values);

        Assert
            .DoesNotContain(
                "ret",
                values);

        Assert
            .DoesNotContain(
                "Secret",
                values);
    }

    [Fact]
    public void An_Interpolated_String_With_No_Holes_Is_Seen_By_Its_Text()
    {
        Assert
            .Contains(
                "Secret",
                ValuesIn(
                    """class C { string S = $"Secret"; }"""));
    }

    [Fact]
    public void No_Trees_Give_No_Values()
    {
        Assert
            .Empty(
                StringLiteralValues
                    .In(
                        []));
    }

    [Fact]
    public void Null_Trees_Are_Rejected()
    {
        Assert
            .Throws<ArgumentNullException>(
                () => StringLiteralValues
                    .In(
                        null!));
    }

    [Fact]
    public void The_Value_Is_Collected_Not_The_Source_Text()
    {
        // An escape in a regular literal and a doubled quote in a verbatim one are decoded: what
        // reflection would compare against is the VALUE.
        var values
            = ValuesIn(
                """class C { string A = "Secret"; string B = @"Se""cret"; }""");

        Assert
            .Contains(
                "Secret",
                values);

        Assert
            .Contains(
                "Se\"cret",
                values);

        Assert
            .DoesNotContain(
                "\\u0053ecret",
                values);
    }

    [Fact]
    public void The_Values_Are_Compared_Ordinally()
    {
        Assert
            .DoesNotContain(
                "secret",
                ValuesIn(
                    """class C { string S = "Secret"; }"""));
    }

    private static HashSet<string> ValuesIn(
        string source)
        => StringLiteralValues
            .In(
                [
                    Parse(
                        source)
                ]);

    [Fact]
    public void The_Values_Of_Every_Tree_Are_Collected()
    {
        var values
            = StringLiteralValues
                .In(
                    [
                        Parse(
                            """class A { string S = "First"; }"""),
                        Parse(
                            """class B { string S = "Second"; }""")
                    ]);

        Assert
            .Contains(
                "First",
                values);

        Assert
            .Contains(
                "Second",
                values);
    }

    private static SyntaxTree Parse(
        string source)
        => CSharpSyntaxTree
            .ParseText(
                source);
}
