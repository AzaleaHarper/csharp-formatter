using Csf.Render;
using Xunit;

namespace Csf.Layout.Tests;

/// <summary>
/// Tests for <see cref="Visitors.DelegateVisitor"/>, exercised end-to-end via
/// <see cref="CSharpDocBuilder.BuildFromSource"/>. Spec § 4.3 (chop_always
/// parameter list), § 4.6 (one-line declaration with trailing semicolon).
/// </summary>
public class DelegateVisitorTests
{
    private readonly DocRenderer _renderer
        = new();

    [Fact]
    public void Delegate_With_Attribute_Renders_Attribute_On_Line_Above()
    {
        var source
            = "[Test] public delegate void D();";

        Assert
            .Equal(
                "[Test]\npublic delegate void D();\n",
                Render(
                    source));
    }

    [Fact]
    public void Delegate_With_Multiple_Parameters_Chops_Each_To_Own_Line()
    {
        var source
            = "public delegate int Comparer<T>(T a, T b);";

        Assert
            .Equal(
                "public delegate int Comparer<T>(\n    T a,\n    T b);\n",
                Render(
                    source));
    }

    [Fact]
    public void Delegate_With_No_Parameters_Renders_Inline()
    {
        var source
            = "public delegate void Action();";

        Assert
            .Equal(
                "public delegate void Action();\n",
                Render(
                    source));
    }

    [Fact]
    public void Delegate_With_Single_Parameter_Chops()
    {
        // Spec § 4.3: chop_always — even one parameter wraps to its own line.
        var source
            = "public delegate void Action(int x);";

        Assert
            .Equal(
                "public delegate void Action(\n    int x);\n",
                Render(
                    source));
    }

    [Fact]
    public void Generic_Delegate_With_Constraint_Renders_Constraint_Indented()
    {
        var source
            = "public delegate T Identity<T>(T x) where T : class;";

        Assert
            .Equal(
                "public delegate T Identity<T>(\n    T x)\n    where T : class;\n",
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
}
