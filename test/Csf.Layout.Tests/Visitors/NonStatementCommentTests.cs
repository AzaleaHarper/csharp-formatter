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
    [Theory]
    [InlineData("[System.Obsolete] /* note */ class C { }", "/* note */")]
    [InlineData(
        "class C { void F(bool b) { if (b) { } /* fallback */ else { } } }",
        "/* fallback */")]
    [InlineData(
        "class C { string F(int n) => n switch { 1 => \"a\", _ => \"b\" /* last */ }; }",
        "/* last */")]
    [InlineData("class C { int F() => 1 /* x */ + 2; }", "/* x */")]
    public void Comment_Survives_Formatting(string source, string expectedComment)
    {
        string formatted = new DocRenderer().Render(CSharpDocBuilder.BuildFromSource(source));
        Assert.Contains(expectedComment, formatted);
    }

    [Fact]
    public void Pragma_At_End_Of_File_Survives()
    {
        const string source = """
            class C { }
            #pragma warning restore CS0168
            """;
        string formatted = new DocRenderer().Render(CSharpDocBuilder.BuildFromSource(source));
        Assert.Contains("#pragma warning restore CS0168", formatted);
    }
}
