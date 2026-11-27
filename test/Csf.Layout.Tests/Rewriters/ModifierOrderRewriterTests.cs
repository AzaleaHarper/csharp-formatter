using Csf.Layout.Rewriters;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace Csf.Layout.Tests.Rewriters;

public sealed class ModifierOrderRewriterTests
{
    [Theory]
    [InlineData(
        "static public void F() { }",
        """public static void F() { }""")]
    [InlineData(
        "async public Task F() => Task.Delay(1);",
        """public async Task F() => Task.Delay(1);""")]
    [InlineData(
        "readonly static int x = 0;",
        """static readonly int x = 0;""")]
    [InlineData(
        "override public string ToString() => \"x\";",
        "public override string ToString() => \"x\";")]
    [InlineData(
        "required public int X { get; set; }",
        """public required int X { get; set; }""")]
    public void Reorders_Modifiers(
        string memberInput,
        string memberExpected)
    {
        var source
            = $"class C {{ {memberInput} }}";

        Assert
            .Contains(
                memberExpected,
                Rewrite(
                    source));
    }

    private static string Rewrite(
        string source)
        => new ModifierOrderRewriter()
            .Visit(
                CSharpSyntaxTree
                    .ParseText(
                        source)
                    .GetRoot())
            .ToFullString();

    [Fact]
    public void Reorders_Modifiers_On_Extension_Block_Member()
    {
        const string input
            = "static class E { extension(string) { static public int F() => 0; } }";

        Assert
            .Equal(
                "static class E { extension(string) { public static int F() => 0; } }",
                Rewrite(
                    input));
    }

    [Fact]
    public void Reorders_Modifiers_On_Type_Declaration()
    {
        const string input
            = "sealed public class C { }";

        Assert
            .Contains(
                "public sealed class C",
                Rewrite(
                    input));
    }

    [Fact]
    public void Reorders_Modifiers_On_Union_Declaration()
    {
        const string input
            = "partial public union Pet(Dog, Cat);";

        Assert
            .Equal(
                "public partial union Pet(Dog, Cat);",
                Rewrite(
                    input));
    }
}
