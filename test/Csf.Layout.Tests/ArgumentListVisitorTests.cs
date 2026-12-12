using Csf.Layout.Visitors;
using Csf.Render;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Csf.Layout.Tests;

/// <summary>
/// Tests for <see cref="ArgumentListVisitor"/>. Spec § 4.3 — chop_always when ≥ 1
/// argument; empty <c>()</c> stays inline. Both ordinary
/// <see cref="ArgumentListSyntax"/> and <see cref="AttributeArgumentListSyntax"/>
/// share the same chopper, so attribute-arg cases live here too. Plan 2 / Task 17.
/// </summary>
public class ArgumentListVisitorTests
{
    private readonly DocRenderer _renderer
        = new();

    [Fact]
    public void Attribute_Argument_With_NameColon_Renders_With_Colon_Prefix()
    {
        // `[Attr(name: "x")]` — NameColon is the positional-name form.
        var attributeArgumentListSyntax
            = ParseAttributeArgumentList(
                """(name: "x")""");

        Assert
            .Equal(
                "(name: \"x\")",
                _renderer
                    .Render(
                        ArgumentListVisitor
                            .Build(
                                attributeArgumentListSyntax)));
    }

    private static AttributeArgumentListSyntax ParseAttributeArgumentList(
        string source)
    {
        // Parse a class declaration with `[A(args)]` and pluck out the attribute's
        // argument list — SyntaxFactory has no direct parser for AttributeList.
        var compilationUnitSyntax
            = SyntaxFactory
                .ParseCompilationUnit(
                    $"[A{source}] class C {{ }}");

        var classDeclarationSyntax
            = (ClassDeclarationSyntax)compilationUnitSyntax
                .Members[0];

        var attributeSyntax
            = classDeclarationSyntax
                .AttributeLists[0]
                .Attributes[0];

        return attributeSyntax
            .ArgumentList!;
    }

    [Fact]
    public void Attribute_Argument_With_NameEquals_Renders_With_Equals_Prefix()
    {
        // `[Attr(Skip = "x")]` — NameEquals is the property/field assignment form.
        var attributeArgumentListSyntax
            = ParseAttributeArgumentList(
                """(Skip = "x")""");

        Assert
            .Equal(
                "(Skip = \"x\")",
                _renderer
                    .Render(
                        ArgumentListVisitor
                            .Build(
                                attributeArgumentListSyntax)));
    }

    [Fact]
    public void Attribute_Mixed_Positional_And_NameEquals_Chops()
    {
        // The May-9 spec lock-in: AttributeArgumentList chops chop_always like
        // ArgumentList. `[Test("x", Skip = "y", Reason = "z")]` chops to one
        // argument per line.
        var attributeArgumentListSyntax
            = ParseAttributeArgumentList(
                """("x", Skip = "y", Reason = "z")""");

        Assert
            .Equal(
                "(\n    \"x\",\n    Skip = \"y\",\n    Reason = \"z\")",
                _renderer
                    .Render(
                        ArgumentListVisitor
                            .Build(
                                attributeArgumentListSyntax)));
    }

    [Theory]
    [InlineData(
        "public class C { private void M() { M(\n1,\n2\n// note\n); } }",
        "public class C\n{\n    private void M()\n    {\n        M(\n            1,\n            2\n            // note\n            );\n    }\n}\n")]
    [InlineData(
        "public class C { private void M() { M(1 /* one */, 2); } }",
        "public class C\n{\n    private void M()\n    {\n        M(\n            1, /* one */\n            2);\n    }\n}\n")]
    [InlineData(
        "public class C { private void M() { M(x => x // note\n); } }",
        "public class C\n{\n    private void M()\n    {\n        M(\n            x => x // note\n            );\n    }\n}\n")]
    public void Comment_Stays_In_Place(
        string source,
        string expected)
        => Assert
            .Equal(
                expected,
                new DocRenderer()
                    .Render(
                        CSharpDocBuilder
                            .BuildFromSource(
                                source)));

    [Fact]
    public void Empty_Argument_List_Renders_Inline()
    {
        var argumentListSyntax
            = ParseArgumentList(
                "()");

        Assert
            .Equal(
                "()",
                _renderer
                    .Render(
                        ArgumentListVisitor
                            .Build(
                                argumentListSyntax)));
    }

    private static ArgumentListSyntax ParseArgumentList(
        string source)
    {
        var invocationExpressionSyntax
            = (InvocationExpressionSyntax)SyntaxFactory
                .ParseExpression(
                    $"f{source}");

        return invocationExpressionSyntax
            .ArgumentList;
    }

    [Fact]
    public void Empty_Attribute_Argument_List_Renders_Inline()
    {
        var attributeArgumentListSyntax
            = ParseAttributeArgumentList(
                "()");

        Assert
            .Equal(
                "()",
                _renderer
                    .Render(
                        ArgumentListVisitor
                            .Build(
                                attributeArgumentListSyntax)));
    }

    [Fact]
    public void Multiple_Arguments_Chop_With_Comma_Per_Line_No_Trailing_Comma()
    {
        var argumentListSyntax
            = ParseArgumentList(
                "(x, y, z)");

        Assert
            .Equal(
                "(\n    x,\n    y,\n    z)",
                _renderer
                    .Render(
                        ArgumentListVisitor
                            .Build(
                                argumentListSyntax)));
    }

    [Fact]
    public void Named_Argument_Renders_With_Colon_Prefix()
    {
        var argumentListSyntax
            = ParseArgumentList(
                "(name: value)");

        Assert
            .Equal(
                "(\n    name: value)",
                _renderer
                    .Render(
                        ArgumentListVisitor
                            .Build(
                                argumentListSyntax)));
    }

    [Fact]
    public void Out_Variable_Declaration_Argument_Renders()
    {
        // `out var result` — argument with `out` modifier and a declaration
        // expression value. Tests both the ref-kind prefix path and that the
        // expression visitor doesn't mangle the declaration form.
        var argumentListSyntax
            = ParseArgumentList(
                "(out var result)");

        Assert
            .Equal(
                "(\n    out var result)",
                _renderer
                    .Render(
                        ArgumentListVisitor
                            .Build(
                                argumentListSyntax)));
    }

    [Fact]
    public void Ref_Argument_Renders_With_Ref_Prefix()
    {
        var argumentListSyntax
            = ParseArgumentList(
                "(ref x)");

        Assert
            .Equal(
                "(\n    ref x)",
                _renderer
                    .Render(
                        ArgumentListVisitor
                            .Build(
                                argumentListSyntax)));
    }

    [Fact]
    public void Single_Argument_Chops_With_Closing_Paren_On_Last_Line()
    {
        var argumentListSyntax
            = ParseArgumentList(
                "(x)");

        Assert
            .Equal(
                "(\n    x)",
                _renderer
                    .Render(
                        ArgumentListVisitor
                            .Build(
                                argumentListSyntax)));
    }

    [Fact]
    public void Single_Inline_Lambda_Argument_Over_Width_Chops_And_Wraps_The_Lambda()
    {
        // Issue #297: the flat form is 97 columns, so the outer group breaks to the
        // § 4.3 chop; at the chopped position the lambda still overflows, so its own
        // group breaks too — `() =>` on the argument line, the body's invocation
        // chopping below it. No line may exceed 80 columns.
        var argumentListSyntax
            = ParseArgumentList(
                """(() => InvokeSomethingWithAnExtremelyLongMethodNameHere(firstArgumentValue, secondArgumentValue))""");

        Assert
            .Equal(
                "(\n"
                    + "    () =>\n"
                    + "        InvokeSomethingWithAnExtremelyLongMethodNameHere(\n"
                    + "            firstArgumentValue,\n"
                    + "            secondArgumentValue))",
                _renderer
                    .Render(
                        ArgumentListVisitor
                            .Build(
                                argumentListSyntax)));
    }

    [Fact]
    public void Single_Inline_Lambda_Argument_That_Fits_Stays_Inline()
    {
        // Gap 6 preserved: a short single-lambda list renders flat, not chopped.
        var argumentListSyntax
            = ParseArgumentList(
                "(x => x.IsActive)");

        Assert
            .Equal(
                "(x => x.IsActive)",
                _renderer
                    .Render(
                        ArgumentListVisitor
                            .Build(
                                argumentListSyntax)));
    }
}
