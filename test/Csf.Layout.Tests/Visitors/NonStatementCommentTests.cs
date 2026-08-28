using Csf.Render;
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
}
