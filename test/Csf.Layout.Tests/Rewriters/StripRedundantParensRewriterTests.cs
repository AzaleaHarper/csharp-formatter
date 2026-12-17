using Csf.Layout.Rewriters.Semantic;
using Csf.Workspace;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace Csf.Layout.Tests.Rewriters;

public sealed class StripRedundantParensRewriterTests
{
    [Theory]
    [InlineData("return (Name(a) // note\n);")]
    [InlineData("return (\n// note\nName(a));")]
    [InlineData("return (Name(a) /* note */);")]
    [InlineData("return (/* note */ Name(a));")]
    public void Keeps_Parens_Around_A_Comment_Just_Inside_Them(
        string statement)
    {
        // Unwrap gives the inner expression the parens' own leading and trailing trivia,
        // so stripping these parens would drop the comment on its first or last token.
        var rewritten
            = Rewrite(
                $"class C {{ string Name(int a) => \"\"; string F(int a) {{ {statement} }} }}");

        Assert
            .Contains(
                "note",
                rewritten);

        Assert
            .Contains(
                "return (",
                rewritten);
    }

    [Theory]
    [InlineData(
        "string name = null; return (name?.Length).Equals(null).ToString();",
        "(name?.Length).Equals",
        "True")]
    [InlineData(
        """string text = null; char? first = (text?.Trim())[0]; return first?.ToString() ?? "none";""",
        "(text?.Trim())[0]",
        "threw NullReferenceException")]
    [InlineData(
        "Box box = null; return (box?.Make)() ?? \"none\";",
        "(box?.Make)()",
        "threw NullReferenceException")]
    [InlineData(
        "string text = null; return (text?.Trim())!.Length.ToString();",
        "(text?.Trim())!.Length",
        "threw NullReferenceException")]
    [InlineData(
        "string text = \"ab\"; return ((text?.Length)?.CompareTo(1)).ToString();",
        "(text?.Length)?.CompareTo(1)",
        "1")]
    [InlineData(
        """return Length().GetAwaiter().GetResult().ToString(); static async Task<int> Length() => (await Task.FromResult("abc")).Length;""",
        "(await Task.FromResult(\"abc\")).Length",
        "3")]
    [InlineData(
        "int x = 5; return (-x).CompareTo(-10).ToString();",
        "(-x).CompareTo",
        "1")]
    [InlineData(
        "object x = 42; return ((x as string)?.Length ?? -1).ToString();",
        "(x as string)?.Length",
        "-1")]
    [InlineData(
        "bool cond = true; int a = 1; int b = 2; return (cond ? a : b).ToString();",
        "(cond ? a : b).ToString()",
        "1")]
    [InlineData(
        "string a = null; string b = \"xyz\"; return (a ?? b).Length.ToString();",
        "(a ?? b).Length",
        "3")]
    [InlineData(
        """int x = 2; return (x switch { 1 => "one", _ => "many" }).ToUpperInvariant();""",
        "(x switch { 1 => \"one\", _ => \"many\" }).ToUpperInvariant()",
        "MANY")]
    public void Keeps_Parens_Around_A_Receiver_Whose_Removal_Changes_The_Result(
        string body,
        string kept,
        string expected)
    {
        // Each operand binds looser than the member access, element access, call, `!` or
        // `?.` applied to it, or, for `a?.b`, would take that operator into its null-
        // conditional chain: `(name?.Length).Equals(null)` asks the nullable int, while
        // `name?.Length.Equals(null)` asks nothing when name is null.
        var source
            = Probe(
                body);

        var rewritten
            = Rewrite(
                source);

        Assert
            .Equal(
                expected,
                Executed
                    .Run(
                        source));

        Assert
            .Equal(
                expected,
                Executed
                    .Run(
                        rewritten));

        Assert
            .Contains(
                kept,
                rewritten);
    }

    [Fact]
    public void Keeps_Parens_Around_An_Assignment_Used_As_A_Value()
    {
        // `x + (y = 1)` — the assignment must stay parenthesised.
        Assert
            .Contains(
                "(y = 1)",
                Rewrite(
                    "class C { int F(int x, int y) { return x + (y = 1); } }"));
    }

    [Fact]
    public void Keeps_Parens_That_Change_Precedence()
    {
        Assert
            .Contains(
                "(a + b) * c",
                Rewrite(
                    "class C { int F(int a, int b, int c) { return (a + b) * c; } }"));
    }

    [Fact]
    public void Keeps_Parens_When_Inner_Precedence_Is_Lower_Than_Parent()
    {
        // The conditional binds looser than `+`; the parens are load-bearing.
        Assert
            .Contains(
                "(b ? 1 : 2)",
                Rewrite(
                    "class C { int F(bool b, int a) { return a + (b ? 1 : 2); } }"));
    }

    [Theory]
    [InlineData(
        """
        static class Probe
        {
            static string F(bool first, bool second) => first + "," + second;

            static int Other(int x) { return (x); }

            public static string Run()
            {
                int a = 1, b = 2, c = 3, d = -4;
                return F((a < b), c > (-d)) + Other(0);
            }
        }
        """,
        "F((a < b), c > (-d))",
        "True,False0")]
    [InlineData(
        """
        static class Probe
        {
            static readonly System.Func<int, int> twice = value => value * 2;

            static int Other(int x) { return (x); }

            public static string Run() => ((/*twice*/twice))(21).ToString() + Other(0);
        }
        """,
        "((/*twice*/twice))(21)",
        "420")]
    public void Keeps_Parens_Whose_Removal_Would_Parse_As_Something_Else(
        string source,
        string kept,
        string expected)
    {
        // Unwrapped, `F(a < b, c > (-d))` parses as a call of a generic `a<b, c>`, and
        // `(/*twice*/twice)(21)` as a cast of `(21)` to a type `twice`. That member keeps its
        // parens; Other still loses its own.
        var rewritten
            = Rewrite(
                source);

        Assert
            .Equal(
                expected,
                Executed
                    .Run(
                        source));

        Assert
            .Equal(
                expected,
                Executed
                    .Run(
                        rewritten));

        Assert
            .Contains(
                kept,
                rewritten);

        Assert
            .Contains(
                "return x;",
                rewritten);
    }

    [Fact]
    public void Strips_Double_Parens()
    {
        Assert
            .Contains(
                "return a + b;",
                Rewrite(
                    "class C { int F(int a, int b) { return ((a + b)); } }"));
    }

    [Fact]
    public void Strips_Parens_And_Keeps_A_Comment_After_Them()
    {
        Assert
            .Contains(
                "G(a + b /* note */, a)",
                Rewrite(
                    """class C { void G(int v, int w) {} void F(int a, int b) { G((a + b) /* note */, a); } }"""));
    }

    [Fact]
    public void Strips_Parens_Around_A_Single_Identifier()
    {
        Assert
            .Contains(
                "return x;",
                Rewrite(
                    "class C { int F(int x) { return (x); } }"));
    }

    [Fact]
    public void Strips_Parens_Around_A_Single_Identifier_In_Expression_Statement()
    {
        Assert
            .Contains(
                "M();",
                Rewrite(
                    "class C { void M() { (M()); } }"));
    }

    [Fact]
    public void Strips_Parens_Around_Higher_Precedence_Inner_Operand()
    {
        // `*` binds tighter than `+`; the parens add nothing.
        Assert
            .Contains(
                "a + b * c",
                Rewrite(
                    "class C { int F(int a, int b, int c) { return a + (b * c); } }"));
    }

    [Theory]
    [InlineData(
        "string x = \"kept\"; return (x);",
        "return x;",
        "kept")]
    [InlineData(
        "int a = 2; int b = 3; int sum = ((a + b)); return sum.ToString();",
        "int sum = a + b;",
        "5")]
    [InlineData(
        "string x = \"abc\"; return (x).Length.ToString();",
        "return x.Length.ToString();",
        "3")]
    [InlineData(
        "Box box = new Box { Text = \"ab\" }; return (box.Text)[1].ToString();",
        "return box.Text[1].ToString();",
        "b")]
    [InlineData(
        "string x = \"kept\"; return(x);",
        "return x;",
        "kept")]
    [InlineData(
        "object o = \"s\"; return ((o)is string).ToString();",
        "(o is string)",
        "True")]
    [InlineData(
        """string word = "ab"; string s = ""; foreach (var c in(word)) { s += c; } return s;""",
        "in word)",
        "ab")]
    [InlineData(
        "int n = 2; switch (n) { case(2): return \"two\"; default: return \"other\"; }",
        "case 2:",
        "two")]
    [InlineData(
        """Task<string> t = Task.FromResult("done"); return Task.Run(async () => await(t)).Result;""",
        "await t)",
        "done")]
    [InlineData(
        """try { throw(new InvalidOperationException("thrown")); } catch (InvalidOperationException e) { return e.Message; }""",
        "throw new InvalidOperationException(",
        "thrown")]
    public void Strips_Parens_Whose_Removal_Keeps_The_Result(
        string body,
        string stripped,
        string expected)
    {
        var source
            = Probe(
                body);

        var rewritten
            = Rewrite(
                source);

        Assert
            .Equal(
                expected,
                Executed
                    .Run(
                        source));

        Assert
            .Equal(
                expected,
                Executed
                    .Run(
                        rewritten));

        Assert
            .Contains(
                stripped,
                rewritten);
    }

    // A probe whose Run() executes `body`; Box gives the receivers a class to read.
    private static string Probe(
        string body)
        => $$"""
            using System;
            using System.Threading.Tasks;
            sealed class Box
            {
                public string Text;
                public Func<string> Make;
            }
            static class Probe
            {
                public static string Run()
                {
                    {{body}}
                }
            }
            """;

    [Fact]
    public void Strips_Redundant_Parens_Around_Argument()
    {
        Assert
            .Contains(
                "G(a + b)",
                Rewrite(
                    """class C { void G(int v) {} void F(int a, int b) { G((a + b)); } }"""));
    }

    [Fact]
    public void Strips_Redundant_Parens_Around_Whole_Return_Value()
    {
        Assert
            .Contains(
                "return a + b;",
                Rewrite(
                    "class C { int F(int a, int b) { return (a + b); } }"));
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

        return new StripRedundantParensRewriter(
            semanticModel)
            .Visit(
                syntaxTree
                    .GetRoot())
            .ToFullString();
    }
}
