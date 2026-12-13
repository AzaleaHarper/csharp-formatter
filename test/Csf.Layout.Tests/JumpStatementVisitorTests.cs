using Csf.Render;
using Xunit;

namespace Csf.Layout.Tests;

/// <summary>
/// Tests for <see cref="Visitors.JumpStatementVisitor"/>, exercised end-to-end via
/// <see cref="CSharpDocBuilder.BuildFromSource"/>. Spec § 4.8 (the surrounding-blank
/// rule belongs to <see cref="Visitors.BlockVisitor"/>; this visitor itself is a leaf
/// renderer for return/break/continue/throw/yield).
/// </summary>
public class JumpStatementVisitorTests
{
    private readonly DocRenderer _renderer
        = new();

    [Theory]
    [InlineData("break")]
    [InlineData("continue")]
    public void Labeled_Jump_Keeps_Its_Target_Label(
        string keyword)
    {
        var source
            = $"public class C {{ public void M() {{ outer: while (true) {{ {keyword}   outer ; }} }} }}";

        Assert
            .Equal(
                $"public class C\n{{\n    public void M()\n    {{\n    outer:\n        while (true)\n        {{\n            {keyword} outer;\n        }}\n    }}\n}}\n",
                Render(
                    source));
    }

    private string Render(
        string source)
        => _renderer
            .Render(
                CSharpDocBuilder
                    .BuildFromSource(
                        source));

    [Fact]
    public void Return_With_Expression_Is_Preserved()
    {
        var source
            = "public class C { public int M() { return 42; } }";

        Assert
            .Equal(
                "public class C\n{\n    public int M()\n    {\n        return 42;\n    }\n}\n",
                Render(
                    source));
    }

    [Fact]
    public void Return_Without_Expression_Is_Preserved()
    {
        var source
            = "public class C { public void M() { return; } }";

        Assert
            .Equal(
                "public class C\n{\n    public void M()\n    {\n        return;\n    }\n}\n",
                Render(
                    source));
    }

    [Fact]
    public void Throw_New_Exception_With_Args_Chops_Argument_List()
    {
        // Plan 4 Task 24g gap 1: a thrown object creation chops its argument list
        // one argument per line, just like a regular invocation.
        var source
            = """public class C { public void M() { throw new System.ArgumentException("a", "b"); } }""";

        Assert
            .Equal(
                "public class C\n{\n    public void M()\n    {\n        throw new System.ArgumentException(\n            \"a\",\n            \"b\");\n    }\n}\n",
                Render(
                    source));
    }

    [Fact]
    public void Throw_With_Expression_Renders_New_Exception()
    {
        var source
            = """public class C { public void M() { throw new System.Exception(); } }""";

        Assert
            .Equal(
                "public class C\n{\n    public void M()\n    {\n        throw new System.Exception();\n    }\n}\n",
                Render(
                    source));
    }

    [Fact]
    public void Throw_Without_Expression_Rethrows()
    {
        // Bare `throw;` rethrow form. Only legal in a catch block (which itself is
        // Task 14 scope), but Roslyn parses it anywhere; the visitor should not crash.
        var source
            = "public class C { public void M() { throw; } }";

        Assert
            .Equal(
                "public class C\n{\n    public void M()\n    {\n        throw;\n    }\n}\n",
                Render(
                    source));
    }

    [Fact]
    public void Yield_Break_Is_Preserved()
    {
        var source
            = """public class C { public System.Collections.Generic.IEnumerable<int> M() { yield break; } }""";

        Assert
            .Equal(
                "public class C\n{\n    public System.Collections.Generic.IEnumerable<int> M()\n    {\n        yield break;\n    }\n}\n",
                Render(
                    source));
    }

    [Fact]
    public void Yield_Return_Is_Preserved()
    {
        var source
            = """public class C { public System.Collections.Generic.IEnumerable<int> M() { yield return 1; } }""";

        Assert
            .Equal(
                "public class C\n{\n    public System.Collections.Generic.IEnumerable<int> M()\n    {\n        yield return 1;\n    }\n}\n",
                Render(
                    source));
    }
}
