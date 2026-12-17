using Csf.Layout.Visitors;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace Csf.Layout.Tests;

/// <summary>
/// Tests for <see cref="NormalizedText.SafeNormalizedText"/> — the interpolation-safe
/// replacement for the <c>WithoutTrivia().NormalizeWhitespace().ToFullString()</c> idiom.
/// Issue #241: Roslyn's <c>NormalizeWhitespace()</c> injects a space inside a verbatim
/// interpolated string whose text begins with an escaped quote (<c>@$"""{x}"</c> →
/// <c>@$" ""{x}"</c>). The helper keeps that construct byte-exact, and is byte-identical
/// to the plain idiom for every node that does not contain it.
/// </summary>
public class NormalizedTextTests
{
    // Roslyn alone renders `with (comparer)`; a with element reads as a call, but a comment stays.
    [Theory]
    [InlineData(
        """Use([with(comparer),"a"]);""",
        """Use([with(comparer), "a"]);""")]
    [InlineData(
        """Use([with /* c */ (comparer),"a"]);""",
        """Use([with /* c */ (comparer), "a"]);""")]
    [InlineData(
        "Use([with // c\n(comparer),\"a\"]);",
        "Use([with // c\r\n (comparer), \"a\"]);")]
    public void SafeNormalizedText_Hugs_Collection_Argument_With_Keyword(
        string source,
        string expected)
        => Assert
            .Equal(
                expected,
                NormalizedText
                    .SafeNormalizedText(
                        SyntaxFactory
                            .ParseStatement(
                                source)));

    [Fact]
    public void SafeNormalizedText_Identical_To_Plain_For_Node_With_No_Interpolation()
    {
        // The overwhelming majority of nodes have no interpolated string at all; the helper
        // is a transparent pass-through to NormalizeWhitespace for them.
        AssertIdenticalToPlain(
            """int    x =  1 +2 ;""");
    }

    [Fact]
    public void SafeNormalizedText_Identical_To_Plain_For_Node_With_Non_Corrupting_Interpolation()
    {
        // A normal `$"..."` string (no verbatim escaped quote) normalizes correctly, so the
        // helper must produce exactly what the plain idiom does — including any hole tightening.
        AssertIdenticalToPlain(
            """return Wrap($"{ a }-{b }");""");
    }

    [Fact]
    public void SafeNormalizedText_Identical_To_Plain_For_Verbatim_Interpolation_Without_Escaped_Quote()
    {
        // A verbatim interpolated string with NO escaped quote normalizes correctly and so
        // stays on the plain path, byte-for-byte.
        AssertIdenticalToPlain(
            """return @$"{key}-{val}";""");
    }

    private static void AssertIdenticalToPlain(
        string source)
    {
        var statementSyntax
            = SyntaxFactory
                .ParseStatement(
                    source);

        var plain
            = statementSyntax
                .WithoutTrivia()
                .NormalizeWhitespace()
                .ToFullString();

        Assert
            .Equal(
                plain,
                NormalizedText
                    .SafeNormalizedText(
                        statementSyntax));
    }

    [Fact]
    public void SafeNormalizedText_Preserves_Eleven_Or_More_Corrupting_Strings_Without_Prefix_Collision()
    {
        // Regression (#241 review): placeholders are `{base}0 … {base}10 …`. Restoring them in
        // insertion order replaces `{base}1` before `{base}10`, so the `{base}1` substring
        // matches INSIDE the still-present `{base}10` token and corrupts it — the 11th string
        // renders with a malformed trailing digit (e.g. `@$"""{h10}"""` → `@$"""{h1}"""0`).
        // Longest-key-first restoration eliminates the prefix collision. Eleven elements force
        // the two-digit placeholder, so this fails on the buggy order and passes on the fix.
        // Asserting each original substring is present isolates the restoration from the
        // array's whitespace reflow (which NormalizeWhitespace performs and is not under test).
        var corruptingStrings
            = Enumerable
                .Range(
                    0,
                    11)
                .Select(
                    i => $"@$\"\"\"{{h{i}}}\"\":v{i},\"")
                .ToList();

        var source
            = $"new[] {{ {string
                .Join(
                    ", ",
                    corruptingStrings)} }}";

        var expressionSyntax
            = SyntaxFactory
                .ParseExpression(
                    source);

        var safeNormalizedText
            = NormalizedText
                .SafeNormalizedText(
                    expressionSyntax);

        foreach (var corruptingString in corruptingStrings)
        {
            Assert
                .Contains(
                    corruptingString,
                    safeNormalizedText);
        }
    }

    [Fact]
    public void SafeNormalizedText_Preserves_Multiple_Corrupting_Strings_In_One_Node()
    {
        // Two corrupting verbatim interpolated strings in the same node each get their own
        // placeholder and are each restored byte-exact.
        var source
            = "(@$\"\"\"{a}\"\"\", @$\"\"\"{b}\"\"\")";

        var expressionSyntax
            = SyntaxFactory
                .ParseExpression(
                    source);

        Assert
            .Equal(
                source,
                NormalizedText
                    .SafeNormalizedText(
                        expressionSyntax)
                    .Trim());
    }

    [Fact]
    public void SafeNormalizedText_Preserves_Verbatim_Interpolated_String_With_Leading_Escaped_Quote()
    {
        // The corrupting shape: a verbatim interpolated string whose first text segment is
        // an escaped quote. The plain idiom injects a space (`@$"""` → `@$" """`); the helper
        // must keep the author's exact characters so the statement round-trips.
        var source
            = "return @$\"\"\"{key}\"\":{val},\";";

        var statementSyntax
            = SyntaxFactory
                .ParseStatement(
                    source);

        Assert
            .Equal(
                source,
                NormalizedText
                    .SafeNormalizedText(
                        statementSyntax)
                    .Trim());
    }

    [Theory]
    [InlineData(
        "yield return [1, 2];",
        "yield return [1, 2];")]
    [InlineData(
        "return [1, 2];",
        "return [1, 2];")]
    [InlineData(
        "yield return /* c */ [1, 2];",
        "yield return /* c */ [1, 2];")]
    [InlineData(
        "return // c\n[1, 2];",
        "return // c\r\n[1, 2];")]
    public void SafeNormalizedText_Spaces_A_Collection_Expression_From_Its_Keyword(
        string source,
        string expected)
        => Assert
            .Equal(
                expected,
                NormalizedText
                    .SafeNormalizedText(
                        SyntaxFactory
                            .ParseStatement(
                                source)));
}
