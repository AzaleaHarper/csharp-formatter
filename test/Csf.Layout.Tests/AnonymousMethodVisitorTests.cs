using Csf.Layout.Visitors;
using Csf.Render;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Csf.Layout.Tests;

/// <summary>
/// Tests for <see cref="AnonymousMethodVisitor"/>: an anonymous method's empty body
/// collapses to <c>delegate { }</c> as a function body's does, a populated body keeps the
/// Allman shape with its statements laid out, and a list of one or more parameters chops as
/// a lambda's does (spec § 10).
/// </summary>
public class AnonymousMethodVisitorTests
{
    private readonly DocRenderer _renderer
        = new();

    [Fact]
    public void A_Collapsed_Bodys_Comment_Stays_Between_The_Braces()
    {
        // The comment of an empty body rides between the braces, as a function body's does.
        var source
            = "public class C { public System.Action Noop => delegate { /* nothing yet */ }; }";

        Assert.Equal(
            "public class C\n{\n    public System.Action Noop\n        => delegate { /* nothing yet */ };\n}\n",
            _renderer
                .Render(
                    CSharpDocBuilder.BuildFromSource(
                        source)));
    }

    [Fact]
    public void A_Populated_Body_Keeps_The_Allman_Shape()
        => Assert.Equal(
            "delegate (\n    int x)\n{\n    x++;\n}",
            Render(
                "delegate (int x) { x++; }"));

    [Fact]
    public void An_Empty_Body_Collapses_Onto_The_Keyword()
        => Assert.Equal(
            "delegate { }",
            Render(
                "delegate { }"));

    [Fact]
    public void An_Empty_Body_With_A_Parameter_List_Collapses_Too()
        => Assert.Equal(
            "delegate (\n    int x) { }",
            Render(
                "delegate (int x) { }"));

    [Fact]
    public void An_Expression_Bodied_Members_Empty_Delegate_Stays_On_The_Arrows_Line()
    {
        // The audit's own case: `=> delegate { };` came out as `delegate`, `{` and `};` on
        // three lines, the normalized text of the block. The anonymous method is laid out by
        // its visitor wherever it stands.
        var source
            = "public class C { public System.Action Noop => delegate { }; }";

        Assert.Equal(
            "public class C\n{\n    public System.Action Noop\n        => delegate { };\n}\n",
            _renderer
                .Render(
                    CSharpDocBuilder.BuildFromSource(
                        source)));
    }

    [Fact]
    public void Several_Parameters_Chop_One_Per_Line()
        => Assert.Equal(
            "delegate (\n    int x,\n    int y)\n{\n    return x + y;\n}",
            Render(
                "delegate (int x, int y) { return x + y; }"));

    [Fact]
    public void The_Modifiers_Lead_The_Keyword()
        => Assert.Equal(
            "async delegate\n{\n    await Run();\n}",
            Render(
                "async delegate { await Run(); }"));

    private string Render(
        string source)
        => _renderer
            .Render(
                AnonymousMethodVisitor.Build(
                    (AnonymousMethodExpressionSyntax)SyntaxFactory.ParseExpression(
                        source)));
}
