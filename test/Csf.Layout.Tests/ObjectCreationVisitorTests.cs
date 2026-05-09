using Csf.Layout.Visitors;
using Csf.Render;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Csf.Layout.Tests;

/// <summary>
/// Tests for <see cref="ObjectCreationVisitor"/>. Spec § 4.3 (chop_always argument
/// list) + § 4.6 (initializer brace block chops). Plan 2 / Task 17.
/// </summary>
public class ObjectCreationVisitorTests
{
    private readonly DocRenderer _renderer = new();

    [Fact]
    public void Empty_Object_Creation_Renders_Inline()
    {
        var creationExpressionSyntax = (ObjectCreationExpressionSyntax)SyntaxFactory.ParseExpression("new Point()");
        Assert.Equal("new Point()", _renderer.Render(ObjectCreationVisitor.Build(creationExpressionSyntax)));
    }

    [Fact]
    public void Object_Creation_With_Args_Chops()
    {
        var creationExpressionSyntax = (ObjectCreationExpressionSyntax)SyntaxFactory.ParseExpression("new Point(1, 2)");
        Assert.Equal(
            "new Point(\n    1,\n    2)",
            _renderer.Render(ObjectCreationVisitor.Build(creationExpressionSyntax)));
    }

    [Fact]
    public void Implicit_Object_Creation_Renders_Without_Type()
    {
        var creationExpressionSyntax =
            (ImplicitObjectCreationExpressionSyntax)SyntaxFactory.ParseExpression("new(1, 2)");
        Assert.Equal(
            "new(\n    1,\n    2)",
            _renderer.Render(ObjectCreationVisitor.Build(creationExpressionSyntax)));
    }

    [Fact]
    public void Object_Creation_With_Empty_Initializer_Renders_Inline_Braces()
    {
        var creationExpressionSyntax = (ObjectCreationExpressionSyntax)SyntaxFactory.ParseExpression("new Point() { }");
        Assert.Equal(
            "new Point() { }",
            _renderer.Render(ObjectCreationVisitor.Build(creationExpressionSyntax)));
    }

    [Fact]
    public void Object_Creation_With_Initializer_Chops_Brace_Block()
    {
        // Acceptance shape: `new Point` on its own line, `{` indented +1 from
        // caller, members at +1 from the brace. The trailing comma after the
        // last element is a Plan 3 rewrite; Plan 2 preserves authored form.
        var creationExpressionSyntax =
            (ObjectCreationExpressionSyntax)SyntaxFactory.ParseExpression("new Point { X = 1, Y = 2 }");
        Assert.Equal(
            "new Point\n    {\n        X = 1,\n        Y = 2\n    }",
            _renderer.Render(ObjectCreationVisitor.Build(creationExpressionSyntax)));
    }

    [Fact]
    public void Object_Creation_With_Args_And_Initializer_Renders_Both()
    {
        var creationExpressionSyntax =
            (ObjectCreationExpressionSyntax)SyntaxFactory.ParseExpression("new Foo(1) { X = 2 }");
        Assert.Equal(
            "new Foo(\n    1)\n    {\n        X = 2\n    }",
            _renderer.Render(ObjectCreationVisitor.Build(creationExpressionSyntax)));
    }
}
