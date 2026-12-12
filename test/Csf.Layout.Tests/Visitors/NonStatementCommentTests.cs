using System.Text.RegularExpressions;
using Csf.Render;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace Csf.Layout.Tests.Visitors;

/// <summary>
/// Plan 4 / Task 4. Comments attached to tokens in positions the renderer does not
/// route through <c>CommentVisitor</c> were silently dropped, failing the round-trip
/// check on 18 corpus files. Each fact formats a snippet and asserts the comment
/// survives: attribute-list-to-type gap, <c>else</c>-keyword leading trivia,
/// switch-expression last-arm/close-brace, in-expression operand tokens, and
/// end-of-file <c>#pragma</c> trailing trivia.
/// </summary>
public sealed class NonStatementCommentTests
{
    [Fact]
    public void Comment_Before_An_Assignment_Operator_Keeps_Its_Own_Line()
    {
        const string source
            = """
            class Node
            {
                Node?[] Children = new Node?[2];

                void M(Node node, int i)
                {
                    node = node.Children[i]

                        // a note on the fallback
                        ??= new Node();

                    node.Children[i]
                        // a note on the plain assignment
                        = node;
                }
            }
            """;

        var formatted
            = RenderKeepingEveryTokenAndComment(
                source);

        Assert
            .Matches(
                @"// a note on the fallback\n\s*\?\?= new Node\(\);",
                formatted);

        Assert
            .Matches(
                @"// a note on the plain assignment\n\s*= node;",
                formatted);
    }

    // Renders the source with no rewrite (the renderer alone) and asserts what csf's
    // round-trip check asserts: the output's tokens equal the input's, and every comment
    // and directive is still there.
    private static string RenderKeepingEveryTokenAndComment(
        string source)
    {
        var tree
            = CSharpSyntaxTree
                .ParseText(
                    source);

        var formatted
            = new DocRenderer()
                .Render(
                    CSharpDocBuilder
                        .Build(
                            (Microsoft.CodeAnalysis.CSharp.Syntax.CompilationUnitSyntax)tree
                                .GetRoot()))
                .Replace(
                    "\r\n",
                    "\n");

        var reparsed
            = CSharpSyntaxTree
                .ParseText(
                    formatted);

        Assert
            .Equal(
                Tokens(
                    tree),
                Tokens(
                    reparsed));

        Assert
            .Equal(
                Comments(
                    tree),
                Comments(
                    reparsed));

        return formatted;
    }

    private static List<string> Tokens(
        SyntaxTree tree)
        => tree
            .GetRoot()
            .DescendantTokens(
                descendIntoTrivia: true)
            .Select(static token => $"{token.Kind()} {token.Text}")
            .ToList();

    private static List<string> Comments(
        SyntaxTree tree)
        => tree
            .GetRoot()
            .DescendantTrivia(
                descendIntoTrivia: true)
            .Where(
                static trivia =>
                    trivia
                        .IsDirective
                    || trivia
                        .IsKind(
                            SyntaxKind.SingleLineCommentTrivia)
                    || trivia
                        .IsKind(
                            SyntaxKind.MultiLineCommentTrivia))
            .Select(
                static trivia =>
                    Regex
                        .Replace(
                            trivia.ToFullString(),
                            @"\s+",
                            " ")
                        .Trim())
            .Order()
            .ToList();

    // --- 2026-12-12: further positions the renderer dropped, each found refusing a
    //     real-world file in the round-trip check (comments or directives lost). ---
    [Fact]
    public void Comment_Between_If_Header_And_Brace_Keeps_Its_Place()
    {
        const string source
            = """
            class C
            {
                void M(bool ready)
                {
                    if (ready)

                        // a note about the branch
                        // on two lines
                    {
                        Run();
                    }

                    Run();
                }
            }
            """;

        var formatted
            = RenderKeepingEveryTokenAndComment(
                source);

        Assert
            .Contains(
                "        if (ready)\n        // a note about the branch\n        // on two lines\n        {\n            Run();",
                formatted);
    }

    // --- Plan 4 / fix-comment-dropping: comments at six further token positions
    //     that the renderer was silently dropping, failing the round-trip check. ---
    [Fact]
    public void Comment_Between_Member_Header_And_Arrow_Survives()
    {
        // Sub-case 1: a `//` comment between an expression-bodied member's `)`
        // and its `=>` arrow is parked in the arrow token's leading trivia.
        const string source
            = """
            class C
            {
                int F(int n) // a note
                    // and another
                    => n + 1;
            }
            """;

        var formatted
            = new DocRenderer()
                .Render(
                    CSharpDocBuilder
                        .BuildFromSource(
                            source));

        Assert
            .Contains(
                "// a note",
                formatted);

        Assert
            .Contains(
                "// and another",
                formatted);
    }

    [Fact]
    public void Comment_In_Argument_List_Survives()
    {
        // Sub-case 3: a `//` comment after an argument's comma is parked on the
        // separator comma's trailing trivia.
        const string source
            = """
            class C
            {
                void F()
                {
                    Call(
                        first, // the first arg
                        second);
                }
            }
            """;

        var formatted
            = new DocRenderer()
                .Render(
                    CSharpDocBuilder
                        .BuildFromSource(
                            source));

        Assert
            .Contains(
                "// the first arg",
                formatted);
    }

    [Fact]
    public void Comment_Mid_Fluent_Call_Chain_Survives()
    {
        // Sub-case 2: a `//` comment between `.Foo()` and the next `.Bar()` is
        // parked in the `.` (member-access operator) token's leading trivia.
        const string source
            = """
            class C
            {
                void F()
                {
                    Builder()
                        // why we do this
                        .Configure();
                }
            }
            """;

        var formatted
            = new DocRenderer()
                .Render(
                    CSharpDocBuilder
                        .BuildFromSource(
                            source));

        Assert
            .Contains(
                "// why we do this",
                formatted);
    }

    [Fact]
    public void Comment_On_Enum_Member_Survives()
    {
        // Sub-case 5: a `//` comment after an enum member's comma is parked on the
        // separator comma's trailing trivia.
        const string source
            = """
            enum E
            {
                A,
                B, // the b
                C,
            }
            """;

        var formatted
            = new DocRenderer()
                .Render(
                    CSharpDocBuilder
                        .BuildFromSource(
                            source));

        Assert
            .Contains(
                "// the b",
                formatted);
    }

    [Fact]
    public void Comment_On_Object_Initializer_Assignment_Survives()
    {
        // Sub-case 4: a `//` comment after an object-initializer entry's comma is
        // parked on the separator comma's trailing trivia.
        const string source
            = """
            class C
            {
                void F()
                {
                    var p = new P
                    {
                        X = 1, // the x
                        Y = 2,
                    };
                }
            }
            """;

        var formatted
            = new DocRenderer()
                .Render(
                    CSharpDocBuilder
                        .BuildFromSource(
                            source));

        Assert
            .Contains(
                "// the x",
                formatted);
    }

    [Fact]
    public void Comment_On_Tuple_Deconstruction_Discard_Survives()
    {
        // Sub-case 3 (discard variant): a `//` comment after a `_,` discard in a
        // tuple deconstruction LHS is parked on the separator comma's trailing trivia.
        const string source
            = """
            class C
            {
                void F()
                {
                    (
                        var a,
                        _, // skipped
                        var c) = Get();
                }
            }
            """;

        var formatted
            = new DocRenderer()
                .Render(
                    CSharpDocBuilder
                        .BuildFromSource(
                            source));

        Assert
            .Contains(
                "// skipped",
                formatted);
    }

    [Theory]
    [InlineData(
        "[System.Obsolete] /* note */ class C { }",
        "/* note */")]
    [InlineData(
        "class C { void F(bool b) { if (b) { } /* fallback */ else { } } }",
        "/* fallback */")]
    [InlineData(
        """class C { string F(int n) => n switch { 1 => "a", _ => "b" /* last */ }; }""",
        "/* last */")]
    [InlineData(
        "class C { int F() => 1 /* x */ + 2; }",
        "/* x */")]
    public void Comment_Survives_Formatting(
        string source,
        string expectedComment)
    {
        var formatted
            = new DocRenderer()
                .Render(
                    CSharpDocBuilder
                        .BuildFromSource(
                            source));

        Assert
            .Contains(
                expectedComment,
                formatted);
    }

    [Fact]
    public void Comments_After_Attribute_Arguments_And_Before_The_Bracket_Survive()
    {
        const string source
            = """
            [assembly: Theme(
                    Location
                       .None, // a note on the first argument
                    // more about the first
                    Location
                       .Source) // a note on the second argument
                // more about the second
            ]

            enum Location { None, Source, }
            """;

        var formatted
            = RenderKeepingEveryTokenAndComment(
                source);

        Assert
            .Contains(
                "    Location.Source)] // a note on the second argument\n// more about the second\n",
                formatted);
    }

    [Fact]
    public void Comments_Around_A_Switch_Arm_Arrow_Survive()
    {
        const string source
            = """
            class C
            {
                int M(int x, bool flag)
                    => x switch
                    {
                        > 10 when flag =>

                            // a note on the big case
                            Big(x, flag),
                        > 5 => // same line
                            Big(x, flag),
                        > 1
                            // before the arrow
                            => x + x + x,
                        _ => 0,
                    };

                int Big(int x, bool flag) => x;
            }
            """;

        var formatted
            = RenderKeepingEveryTokenAndComment(
                source);

        Assert
            .Matches(
                @"> 10 when flag =>\n\s*// a note on the big case\n\s*Big\(",
                formatted);

        Assert
            .Contains(
                "> 5 => // same line",
                formatted);

        Assert
            .Contains(
                "// before the arrow",
                formatted);
    }

    [Theory]
    [InlineData("int _field;")]
    [InlineData("int Property { get; set; }")]
    [InlineData("C() { }")]
    [InlineData("void Method() { }")]
    [InlineData("event System.Action Changed;")]
    [InlineData("int this[int i] => i;")]
    [InlineData("public static C operator +(C a, C b) => a;")]
    [InlineData("delegate void Handler();")]
    [InlineData("class Nested { }")]
    public void Directive_And_Comment_Between_Attribute_And_Member_Keep_Their_Place(
        string member)
    {
        // Only types and methods routed this trivia before; every other member kind
        // dropped it.
        var source
            = $$"""
            class C
            {
            #pragma warning disable CS0618
                [System.Obsolete]
            #pragma warning restore CS0618
                // between the attribute and the member
                {{member}}
            }
            """;

        var formatted
            = RenderKeepingEveryTokenAndComment(
                source);

        Assert
            .Matches(
                @"\[System\.Obsolete\]\n#pragma warning restore CS0618\n\s*// between the attribute and the member\n",
                formatted);
    }

    [Fact]
    public void Directive_Between_Accessor_Attribute_And_Keyword_Keeps_Its_Place()
    {
        const string source
            = """
            class C
            {
                int Value
                {
                    get => 1;
                    [System.Obsolete]
                    // between the attribute and the accessor
                    set { }
                }
            }
            """;

        var formatted
            = RenderKeepingEveryTokenAndComment(
                source);

        Assert
            .Matches(
                @"\[System\.Obsolete\]\n\s*// between the attribute and the accessor\n\s*set",
                formatted);
    }

    [Fact]
    public void Leading_Comment_Before_Assembly_Attribute_Survives()
    {
        // Sub-case 6: a file-header `//` comment before the first `[assembly:]`
        // attribute list is parked in that list's leading trivia.
        const string source
            = """
            using System;

            // file header comment
            [assembly: CLSCompliant(true)]
            """;

        var formatted
            = new DocRenderer()
                .Render(
                    CSharpDocBuilder
                        .BuildFromSource(
                            source));

        Assert
            .Contains(
                "// file header comment",
                formatted);
    }

    [Fact]
    public void Pragma_At_End_Of_File_Survives()
    {
        const string source
            = """
            class C { }
            #pragma warning restore CS0168
            """;

        var formatted
            = new DocRenderer()
                .Render(
                    CSharpDocBuilder
                        .BuildFromSource(
                            source));

        Assert
            .Contains(
                "#pragma warning restore CS0168",
                formatted);
    }

    [Fact]
    public void Pragma_Between_Member_Header_And_Body_Keeps_Its_Place()
    {
        // Visual Studio's "suppress in source" shape: the restore sits between the
        // header and the `{`.
        const string source
            = """
            class C
            {
            #pragma warning disable CA1822 // Mark members as static
                public void M()
            #pragma warning restore CA1822 // Mark members as static
                {
                    System.Console.WriteLine();
                }
            #pragma warning disable CS8618 // Non-nullable field
                public C()
            #pragma warning restore CS8618 // Non-nullable field
                {
                }
            }
            """;

        var formatted
            = RenderKeepingEveryTokenAndComment(
                source);

        Assert
            .Contains(
                "    public void M()\n#pragma warning restore CA1822 // Mark members as static\n    {",
                formatted);

        Assert
            .Contains(
                "    public C()\n#pragma warning restore CS8618 // Non-nullable field\n    {\n    }",
                formatted);
    }

    [Theory]
    [InlineData("class K { int a; };")]
    [InlineData("record R { public int Id { get; set; } };")]
    [InlineData("struct S { };")]
    [InlineData("enum E { A, };")]
    [InlineData("namespace N { class K { } };")]
    public void Semicolon_After_A_Body_Is_Kept(
        string declaration)
    {
        // RedundantEmptyStatementRewriter removes it; the renderer must still keep one
        // that reaches it, as one carrying a comment does.
        var formatted
            = RenderKeepingEveryTokenAndComment(
                declaration);

        Assert
            .Contains(
                "};",
                formatted);
    }
}
