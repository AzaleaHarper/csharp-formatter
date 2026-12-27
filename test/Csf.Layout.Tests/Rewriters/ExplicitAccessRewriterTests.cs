using Csf.Layout.Rewriters;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace Csf.Layout.Tests.Rewriters;

public sealed class ExplicitAccessRewriterTests
{
    [Fact]
    public void Adds_Internal_To_Bare_Class()
    {
        Assert.Contains(
            "internal class C",
            Rewrite("class C { }"));
    }

    [Fact]
    public void Adds_Internal_To_Bare_Union_And_Private_To_Its_Members()
    {
        Assert.Equal(
            "internal union Pet(Dog, Cat) { private bool F() => true; }",
            Rewrite("union Pet(Dog, Cat) { bool F() => true; }"));
    }

    [Theory]
    [InlineData("class C\n{\n#if X\n    public\n#endif\n    static int F;\n}")]
    [InlineData(
        "class C\n{\n#if X\n    int a; [B] public // why\n#endif\n    int F;\n}")]
    [InlineData(
        "class C\n{\n#if X\n    public\n#elif Y\n    static\n#endif\n    int F;\n}")]
    [InlineData(
        "class C\n{\n    static\n#if X\n    public\n#endif\n    int F;\n}")]
    [InlineData("class C\n{\n#if X\n    partial\n#endif\n    class F { }\n}")]
    public void Adds_Nothing_Where_A_Branch_That_Is_Off_Holds_The_Access(
        string source)
        => Assert.DoesNotContain(
            "private",
            Rewrite(source));

    [Fact]
    public void Adds_Private_Before_Existing_Non_Access_Modifier()
    {
        // A member with a non-access modifier must gain `private` without
        // duplicating the leading trivia or doubling the inter-modifier space.
        Assert.Contains(
            "private static void F()",
            Rewrite("""class C { static void F() { } }"""));
    }

    // The controls: a branch that holds other modifiers, or whole members, is not in the way.
    [Theory]
    [InlineData("class C\n{\n#if X\n    unsafe\n#endif\n    static int F;\n}")]
    [InlineData(
        "class C\n{\n#if X\n    public int G;\n#endif\n    static int F;\n}")]
    public void Adds_Private_Below_Another_Branch(
        string source)
        => Assert.Contains(
            "private static int F",
            Rewrite(source));

    [Fact]
    public void Adds_Private_To_Class_Field()
    {
        Assert.Contains(
            "private int _x",
            Rewrite("class C { int _x; }"));
    }

    [Fact]
    public void Adds_Private_To_Method()
    {
        Assert.Contains(
            "private void F()",
            Rewrite("class C { void F() { } }"));
    }

    [Fact]
    public void Adds_Private_Without_Disturbing_Attribute_Or_Doc_Comment()
    {
        // The access keyword is inserted after the attribute list, so its
        // leading trivia must come from the first non-attribute token — never
        // from the attribute's `[`, which would drag the doc comment past it.
        const string source
            = """
            class C
            {
                /// <summary>doc</summary>
                [System.Obsolete]
                void F() { }
            }
            """;

        var output
            = Rewrite(source);

        var doc
            = output.IndexOf(
                "<summary>",
                System.StringComparison.Ordinal);

        var attr
            = output.IndexOf(
                "[System.Obsolete]",
                System.StringComparison.Ordinal);

        var priv
            = output.IndexOf(
                "private void F",
                System.StringComparison.Ordinal);

        Assert.True(
            doc < attr
                && attr < priv,
            $"expected doc < attr < private:\n{output}");
    }

    [Fact]
    public void Does_Not_Add_Internal_To_File_Local_Type()
    {
        // A `file`-local type cannot carry an accessibility modifier (CS9052).
        Assert.DoesNotContain(
            "internal",
            Rewrite("file sealed class C { }"));
    }

    [Fact]
    public void Does_Not_Add_Internal_To_Partial_Type()
    {
        // A partial type may declare its accessibility on another partial in another
        // file; adding `internal` here risks conflicting with a `public` sibling (CS0262).
        Assert.DoesNotContain(
            "internal",
            Rewrite("static partial class C { }"));
    }

    [Fact]
    public void Does_Not_Touch_Enum_Members()
    {
        Assert.DoesNotContain(
            "private A",
            Rewrite("enum E { A, B }"));
    }

    [Fact]
    public void Does_Not_Touch_Interface_Members()
    {
        var source
            = "interface I { void F(); int X { get; } }";

        var output
            = Rewrite(source);

        Assert.DoesNotContain(
            "private void F",
            output);

        Assert.DoesNotContain(
            "private int X",
            output);
    }

    [Fact]
    public void Does_Not_Touch_Static_Constructor()
    {
        Assert.DoesNotContain(
            "private static C",
            Rewrite("""class C { static C() { } }"""));
    }

    [Fact]
    public void Extension_Block_Takes_No_Access_But_Its_Members_Do()
    {
        // `extension` has no modifier slot (CS0106); its members default to private like any other.
        Assert.Equal(
            "internal static class E { extension(string text) { private int F() => 0; } }",
            Rewrite(
                """static class E { extension(string text) { int F() => 0; } }"""));
    }

    [Fact]
    public void Leaves_Existing_Access_Alone()
    {
        Assert.Contains(
            "public class C",
            Rewrite("public class C { }"));

        Assert.Contains(
            "protected int _x",
            Rewrite("""class C { protected int _x; }"""));
    }

    private static string Rewrite(
        string source)
        => new ExplicitAccessRewriter()
            .Visit(
                CSharpSyntaxTree.ParseText(source)
                    .GetRoot())
            .ToFullString();
}
