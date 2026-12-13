using Csf.Render;
using Xunit;

namespace Csf.Layout.Tests;

/// <summary>
/// Tests for <see cref="Visitors.IndexerVisitor"/>, exercised end-to-end via
/// <see cref="CSharpDocBuilder.BuildFromSource"/>. Spec § 4.6: indexer bodies follow
/// property rules — expression-bodied <c>=&gt;</c> wraps to its own indented line,
/// accessor blocks use Allman. The bracketed parameter list (<c>[int i]</c>) chops
/// per § 4.3.
/// </summary>
public class IndexerVisitorTests
{
    private readonly DocRenderer _renderer
        = new();

    [Fact]
    public void Abstract_Indexer_Bare_Get_Set_Renders_Inline_Auto_Style()
    {
        // Indexers cannot be true auto-implemented but abstract indexers DO render with
        // the inline-auto shape (`{ get; set; }`) since both accessors are bare.
        var source
            = """public abstract class C { public abstract int this[int i] { get; set; } }""";

        Assert
            .Equal(
                "public abstract class C\n{\n    public abstract int this[\n        int i] { get; set; }\n}\n",
                Render(
                    source));
    }

    [Fact]
    public void Expression_Bodied_Indexer_Wraps_With_Arrow_At_Line_Start()
    {
        // Spec § 4.6: indexer `=>` always on a new line; param list always chops.
        var source
            = "public class C { public int this[int i] => 0; }";

        Assert
            .Equal(
                "public class C\n{\n    public int this[\n        int i]\n        => 0;\n}\n",
                Render(
                    source));
    }

    [Fact]
    public void Indexer_With_Attribute_Renders_Attribute_On_Line_Above()
    {
        var source
            = "public class C { [Test] public int this[int i] => 0; }";

        Assert
            .Equal(
                "public class C\n{\n    [Test]\n    public int this[\n        int i]\n        => 0;\n}\n",
                Render(
                    source));
    }

    [Fact]
    public void Indexer_With_Empty_Block_Get_Renders_Allman()
    {
        var source
            = "public class C { public int this[int i] { get { } } }";

        Assert
            .Equal(
                "public class C\n{\n    public int this[\n        int i]\n    {\n        get\n        {\n        }\n    }\n}\n",
                Render(
                    source));
    }

    [Fact]
    public void Indexer_With_Multiple_Params_Chops_Each()
    {
        var source
            = "public class C { public int this[int i, int j] => 0; }";

        Assert
            .Equal(
                "public class C\n{\n    public int this[\n        int i,\n        int j]\n        => 0;\n}\n",
                Render(
                    source));
    }

    [Fact]
    public void Indexer_With_Statements_In_Accessor_Renders_Through_BlockVisitor()
    {
        // Phase C / Task 11: indexer getter with a return statement renders through
        // BlockVisitor at +1 from the accessor's brace level.
        var source
            = """public class C { public int this[int i] { get { return 0; } } }""";

        Assert
            .Equal(
                "public class C\n{\n    public int this[\n        int i]\n    {\n        get\n        {\n            return 0;\n        }\n    }\n}\n",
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
