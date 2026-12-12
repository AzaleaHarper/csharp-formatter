using Csf.Layout.Rewriters.Semantic;
using Csf.Workspace;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace Csf.Layout.Tests.Rewriters;

public sealed class ConcatToInterpolationRewriterTests
{
    [Fact]
    public void Drops_An_Empty_Literal_From_The_Interpolation()
    {
        // `s + ""` is `$"{s}"`: an empty text token in the rewritten tree is not in its
        // reparse, and the round-trip check refused the file.
        const string source
            = """
            class C
            {
                private const string Prefix = "p:";

                string N(string s) => s + "";

                string P() => "" + Prefix + "" + "x";
            }
            """;

        var syntaxTree
            = CSharpSyntaxTree
                .ParseText(
                    source);

        var rewritten
            = new ConcatToInterpolationRewriter(
                SemanticModelProvider
                    .ForSingleTree(
                        syntaxTree))
                .Visit(
                    syntaxTree.GetRoot());

        Assert
            .Contains(
                "=> $\"{s}\";",
                rewritten.ToFullString());

        Assert
            .Contains(
                "=> $\"{Prefix}x\";",
                rewritten.ToFullString());

        Assert
            .DoesNotContain(
                rewritten.DescendantTokens(),
                static token =>
                    token
                        .IsKind(
                            SyntaxKind.InterpolatedStringTextToken)
                    && token.Text.Length == 0);
    }

    [Fact]
    public void Drops_The_Parens_Around_A_Converted_Chain()
    {
        // #284: `("test@" + domain)` converted to `($"test@{domain}")` kept the
        // wrapper that was load-bearing for the concat — but an interpolated
        // string is a primary expression, so the parens are pure noise
        // (IDE0047) in every context and must go with the conversion.
        var output
            = Rewrite(
                """class C { string F(string domain) { return M(("test@" + domain)); } string M(string s) => s; }""");

        Assert
            .Contains(
                "M($\"test@{domain}\")",
                output);
    }

    private static string Rewrite(
        string source)
    {
        var syntaxTree
            = CSharpSyntaxTree
                .ParseText(
                    source);

        var semanticModel
            = SemanticModelProvider
                .ForSingleTree(
                    syntaxTree);

        return new ConcatToInterpolationRewriter(
            semanticModel)
            .Visit(
                syntaxTree.GetRoot())
            .ToFullString();
    }

    [Fact]
    public void Escapes_Braces_And_Quotes_In_Literal_Text()
    {
        // A literal containing { } " \ must be escaped inside the interpolation.
        var output
            = Rewrite(
                "class C { string F(string x) { return \"a{b}\\\"c\\\\d\" + x; } }");

        Assert
            .Contains(
                "$\"a{{b}}\\\"c\\\\d{x}\"",
                output);
    }

    [Fact]
    public void Keeps_The_Parens_Around_A_Preexisting_Interpolated_String()
    {
        // Paren removal rides ON the conversion only — a `($"...")` already in
        // the source is not this rule's business.
        var output
            = Rewrite(
                """class C { string F(string domain) { return M(($"test@{domain}")); } string M(string s) => s; }""");

        Assert
            .Contains(
                "M(($\"test@{domain}\"))",
                output);
    }

    [Fact]
    public void Leaves_All_Literal_Concatenation_Alone()
    {
        // A concat of only string literals has no interpolation holes; converting it
        // to $"..." gains nothing and yields a CONSTANT interpolated string (a C# 10
        // feature) that fails to compile in a constant context (attribute / const)
        // under an older language version (CS8370). Regression for Stateless's
        // [assembly: InternalsVisibleTo("..." + "...")].
        var output
            = Rewrite(
                "class C { const string S = \"a\" + \"b\" + \"c\"; }");

        Assert
            .DoesNotContain(
                "$\"",
                output);

        Assert
            .Contains(
                "\"a\" + \"b\" + \"c\"",
                output);
    }

    [Fact]
    public void Leaves_Already_Interpolated_Operand_Alone()
    {
        // An operand that is itself an interpolated string is left untouched.
        var output
            = Rewrite(
                "class C { string F(string x) { return \"hi \" + $\"{x}\"; } }");

        Assert
            .DoesNotContain(
                "$\"hi ",
                output);
    }

    [Fact]
    public void Leaves_Char_Plus_Char_Alone()
    {
        // 'a' + 'b' is integer arithmetic, not string concatenation.
        var output
            = Rewrite(
                "class C { int F() { return 'a' + 'b'; } }");

        Assert
            .DoesNotContain(
                "$\"",
                output);
    }

    [Fact]
    public void Leaves_Integer_Addition_Alone()
    {
        Assert
            .Contains(
                "a + b",
                Rewrite(
                    "class C { int F(int a, int b) { return a + b; } }"));
    }

    [Fact]
    public void Leaves_Invocation_Operand_Alone()
    {
        // A method call could have a side effect; only simple names / member access
        // are rewritten, so this concatenation is kept.
        var output
            = Rewrite(
                """class C { string G() { return "y"; } string F() { return "hi " + G(); } }""");

        Assert
            .Contains(
                "\"hi \" + G()",
                output);

        Assert
            .DoesNotContain(
                "$\"",
                output);
    }

    [Fact]
    public void Leaves_Plus_Equals_Alone()
    {
        // Compound assignment is not a BinaryExpression and is never rewritten.
        var output
            = Rewrite(
                "class C { void F(string x) { x += \"!\"; } }");

        Assert
            .Contains(
                "x += \"!\"",
                output);
    }

    [Fact]
    public void Rewrites_Char_Operand_When_Chain_Is_String_Typed()
    {
        // "x" + 'a' is string concatenation; the char becomes an interpolation hole.
        var output
            = Rewrite(
                "class C { string F() { return \"x\" + 'a'; } }");

        Assert
            .Contains(
                "$\"x{'a'}\"",
                output);
    }

    [Fact]
    public void Rewrites_Member_Access_Operand()
    {
        var output
            = Rewrite(
                """class C { string Name; string F() { return "hi " + this.Name; } }""");

        Assert
            .Contains(
                "$\"hi {this.Name}\"",
                output);
    }

    [Fact]
    public void Rewrites_String_Plus_Variable_To_Interpolation()
    {
        var output
            = Rewrite(
                "class C { string F(string name) { return \"hi \" + name; } }");

        Assert
            .Contains(
                "$\"hi {name}\"",
                output);
    }

    [Fact]
    public void Rewrites_Three_Operand_Chain()
    {
        var output
            = Rewrite(
                "class C { string F(string x) { return \"a\" + x + \"b\"; } }");

        Assert
            .Contains(
                "$\"a{x}b\"",
                output);
    }
}
