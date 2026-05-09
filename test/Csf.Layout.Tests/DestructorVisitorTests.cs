using Csf.Render;
using Xunit;

namespace Csf.Layout.Tests;

/// <summary>
/// Tests for <see cref="Visitors.DestructorVisitor"/>, exercised end-to-end via
/// <see cref="CSharpDocBuilder.BuildFromSource"/>. Spec § 4.5 (Allman braces),
/// § 4.6 (block-bodied only — expression bodies throw).
/// </summary>
public class DestructorVisitorTests
{
    private readonly DocRenderer _renderer = new();

    [Fact]
    public void Empty_Destructor_Renders_With_Allman_Body()
    {
        var source = "public class Foo { ~Foo() { } }";
        Assert.Equal(
            "public class Foo\n{\n    ~Foo()\n    {\n    }\n}\n",
            Render(source));
    }

    [Fact]
    public void Destructor_With_Statements_In_Body_Throws_Until_Task_11()
    {
        var source = "public class Foo { ~Foo() { var x = 1; } }";
        Assert.Throws<NotImplementedException>(() => CSharpDocBuilder.BuildFromSource(source));
    }

    [Fact]
    public void Expression_Bodied_Destructor_Throws_Per_Spec()
    {
        var source = "public class Foo { ~Foo() => System.Console.WriteLine(); }";
        Assert.Throws<NotImplementedException>(() => CSharpDocBuilder.BuildFromSource(source));
    }

    private string Render(string source)
        => _renderer.Render(CSharpDocBuilder.BuildFromSource(source));
}
