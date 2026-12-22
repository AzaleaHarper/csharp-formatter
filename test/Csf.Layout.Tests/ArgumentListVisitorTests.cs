using Csf.Layout.Visitors;
using Csf.Render;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Csf.Layout.Tests;

/// <summary>
/// Tests for <see cref="ArgumentListVisitor"/> (spec § 3). <see cref="ArgumentListSyntax"/> and
/// <see cref="AttributeArgumentListSyntax"/> share one chopper, so attribute cases live here too.
/// </summary>
public class ArgumentListVisitorTests
{
    private readonly DocRenderer _renderer
        = new();

    [Theory]
    [InlineData("(\"x\")")]
    [InlineData("(1)")]
    [InlineData("(typeof(C))")]
    [InlineData("(nameof(C))")]
    [InlineData("(Name = 1)")]
    public void A_Single_Atom_Attribute_Argument_Stays_Inline(
        string list)
    {
        // Spec § 3, exception 2.
        Assert.Equal(
            list,
            _renderer
                .Render(
                    ArgumentListVisitor.Build(
                        ParseAttributeArgumentList(
                            list))));
    }

    [Theory]
    [InlineData(
        "(new[] { 1, 2 })",
        "(\n    new[]\n    {\n        1,\n        2\n    })")]
    [InlineData(
        "([1, 2])",
        "(\n    [\n        1,\n        2\n    ])")]
    [InlineData(
        "(Sizes = new[] { 1 })",
        "(\n    Sizes = new[]\n    {\n        1\n    })")]
    public void A_Single_Attribute_Argument_With_Parts_Chops(
        string list,
        string expected)
    {
        // An initializer or a collection has parts, so the one argument breaks as a call's
        // would (spec § 3); the commas are the tree's, the rewriter having run before layout.
        Assert.Equal(
            expected,
            _renderer
                .Render(
                    ArgumentListVisitor.Build(
                        ParseAttributeArgumentList(
                            list))));
    }

    [Theory]
    [InlineData(
        "(p => p.Age >= 18)",
        "(\n    p => p.Age >= 18)")]
    [InlineData(
        "(x => Use(x))",
        "(\n    x => Use(\n        x))")]
    [InlineData(
        "(x => x.Name, 1)",
        "(\n    x => x.Name,\n    1)")]
    [InlineData(
        "(x => x.Name /* why */)",
        "(\n    x => x.Name /* why */)")]
    [InlineData(
        "(someParameterName => someParameterName.AnExtremelyLongPropertyNameRunningPastTheWidth)",
        "(\n    someParameterName => someParameterName.AnExtremelyLongPropertyNameRunningPastTheWidth)")]
    public void A_Sole_Lambda_Argument_Chops_Unless_Its_Atom_Body_Fits_Beside_The_Paren(
        string source,
        string expected)
    {
        // A pair body, a body with parts, a second argument, a comment, or a line past the
        // width: the list chops as any list of arguments does (spec § 3).
        Assert.Equal(
            expected,
            _renderer
                .Render(
                    ArgumentListVisitor.Build(
                        ParseArgumentList(
                            source))));
    }

    [Fact]
    public void A_Sole_Lambda_Argument_With_An_Atom_Body_Stays_Beside_The_Paren()
    {
        // One parameter and an atom body read as one fact (spec § 3, exception 9).
        var argumentListSyntax
            = ParseArgumentList(
                "(x => x.IsActive)");

        Assert.Equal(
            "(x => x.IsActive)",
            _renderer
                .Render(
                    ArgumentListVisitor.Build(
                        argumentListSyntax)));
    }

    [Fact]
    public void A_Sole_Lambda_Arguments_Body_Breaks_From_The_Argument_Line()
    {
        // The lambda's body follows its arrow and chops as a call does anywhere, its
        // arguments one level in from the argument's line (spec § 3).
        var argumentListSyntax
            = ParseArgumentList(
                """(() => InvokeSomethingWithAnExtremelyLongMethodNameHere(firstArgumentValue, secondArgumentValue))""");

        Assert.Equal(
            "(\n"
                + "    () => "
                + "InvokeSomethingWithAnExtremelyLongMethodNameHere(\n"
                + "        firstArgumentValue,\n"
                + "        secondArgumentValue))",
            _renderer
                .Render(
                    ArgumentListVisitor.Build(
                        argumentListSyntax)));
    }

    [Fact]
    public void Attribute_Argument_With_NameColon_Renders_With_Colon_Prefix()
    {
        // `[Attr(name: "x")]` — NameColon is the positional-name form.
        var attributeArgumentListSyntax
            = ParseAttributeArgumentList(
                """(name: "x")""");

        Assert.Equal(
            "(name: \"x\")",
            _renderer
                .Render(
                    ArgumentListVisitor.Build(
                        attributeArgumentListSyntax)));
    }

    [Fact]
    public void Attribute_Argument_With_NameEquals_Renders_With_Equals_Prefix()
    {
        // `[Attr(Skip = "x")]` — NameEquals is the property/field assignment form.
        var attributeArgumentListSyntax
            = ParseAttributeArgumentList(
                """(Skip = "x")""");

        Assert.Equal(
            "(Skip = \"x\")",
            _renderer
                .Render(
                    ArgumentListVisitor.Build(
                        attributeArgumentListSyntax)));
    }

    [Fact]
    public void Attribute_Mixed_Positional_And_NameEquals_Chops()
    {
        // An attribute's list chops as a call's does: one argument per line.
        var attributeArgumentListSyntax
            = ParseAttributeArgumentList(
                """("x", Skip = "y", Reason = "z")""");

        Assert.Equal(
            "(\n    \"x\",\n    Skip = \"y\",\n    Reason = \"z\")",
            _renderer
                .Render(
                    ArgumentListVisitor.Build(
                        attributeArgumentListSyntax)));
    }

    [Theory]
    [InlineData(
        "public class C { private void M() { M(\n1,\n2\n// note\n); } }",
        "public class C\n{\n    private void M()\n    {\n        M(\n            1,\n            2\n            // note\n            );\n    }\n}\n")]
    [InlineData(
        "public class C { private void M() { M(1 /* one */, 2); } }",
        "public class C\n{\n    private void M()\n    {\n        M(\n            1 /* one */,\n            2);\n    }\n}\n")]
    [InlineData(
        "public class C { private void M() { M(1, 2 /* two */); } }",
        "public class C\n{\n    private void M()\n    {\n        M(\n            1,\n            2 /* two */);\n    }\n}\n")]
    [InlineData(
        "public class C { private void M() { M(1 /* one */, /* b: */ 2); } }",
        "public class C\n{\n    private void M()\n    {\n        M(\n            1 /* one */,\n            /* b: */ 2);\n    }\n}\n")]
    [InlineData(
        "public class C { private void M() { M(1 /* one */ // note\n, 2); } }",
        "public class C\n{\n    private void M()\n    {\n        M(\n            1 /* one */, // note\n            2);\n    }\n}\n")]
    [InlineData(
        "public class C { private void M() { M(x => x // note\n); } }",
        "public class C\n{\n    private void M()\n    {\n        M(\n            x => x // note\n            );\n    }\n}\n")]
    public void Comment_Stays_In_Place(
        string source,
        string expected)
        => Assert.Equal(
            expected,
            new DocRenderer()
                .Render(
                    CSharpDocBuilder.BuildFromSource(
                        source)));

    [Fact]
    public void Empty_Argument_List_Renders_Inline()
    {
        var argumentListSyntax
            = ParseArgumentList(
                "()");

        Assert.Equal(
            "()",
            _renderer
                .Render(
                    ArgumentListVisitor.Build(
                        argumentListSyntax)));
    }

    [Fact]
    public void Empty_Attribute_Argument_List_Renders_Inline()
    {
        var attributeArgumentListSyntax
            = ParseAttributeArgumentList(
                "()");

        Assert.Equal(
            "()",
            _renderer
                .Render(
                    ArgumentListVisitor.Build(
                        attributeArgumentListSyntax)));
    }

    private static AttributeArgumentListSyntax ParseAttributeArgumentList(
        string source)
    {
        // SyntaxFactory has no parser for an attribute argument list, so parse a class and pluck it out.
        var compilationUnitSyntax
            = SyntaxFactory.ParseCompilationUnit(
                $"[A{source}] class C {{ }}");

        var classDeclarationSyntax
            = (ClassDeclarationSyntax)compilationUnitSyntax.Members[0];

        var attributeSyntax
            = classDeclarationSyntax
                .AttributeLists[0]
                .Attributes[0];

        return attributeSyntax.ArgumentList!;
    }

    [Fact]
    public void Multiple_Arguments_Chop_With_Comma_Per_Line_No_Trailing_Comma()
    {
        var argumentListSyntax
            = ParseArgumentList(
                "(x, y, z)");

        Assert.Equal(
            "(\n    x,\n    y,\n    z)",
            _renderer
                .Render(
                    ArgumentListVisitor.Build(
                        argumentListSyntax)));
    }

    [Fact]
    public void Named_Argument_Renders_With_Colon_Prefix()
    {
        var argumentListSyntax
            = ParseArgumentList(
                "(name: value)");

        Assert.Equal(
            "(\n    name: value)",
            _renderer
                .Render(
                    ArgumentListVisitor.Build(
                        argumentListSyntax)));
    }

    [Fact]
    public void Out_Variable_Declaration_Argument_Renders()
    {
        // Covers the ref-kind prefix and that the declaration expression is not mangled.
        var argumentListSyntax
            = ParseArgumentList(
                "(out var result)");

        Assert.Equal(
            "(\n    out var result)",
            _renderer
                .Render(
                    ArgumentListVisitor.Build(
                        argumentListSyntax)));
    }

    [Fact]
    public void Ref_Argument_Renders_With_Ref_Prefix()
    {
        var argumentListSyntax
            = ParseArgumentList(
                "(ref x)");

        Assert.Equal(
            "(\n    ref x)",
            _renderer
                .Render(
                    ArgumentListVisitor.Build(
                        argumentListSyntax)));
    }

    [Fact]
    public void Single_Argument_Chops_With_Closing_Paren_On_Last_Line()
    {
        var argumentListSyntax
            = ParseArgumentList(
                "(x)");

        Assert.Equal(
            "(\n    x)",
            _renderer
                .Render(
                    ArgumentListVisitor.Build(
                        argumentListSyntax)));
    }

    private static ArgumentListSyntax ParseArgumentList(
        string source)
    {
        var invocationExpressionSyntax
            = (InvocationExpressionSyntax)SyntaxFactory.ParseExpression(
                $"f{source}");

        return invocationExpressionSyntax.ArgumentList;
    }
}
