using Csf.Render;
using Xunit;

namespace Csf.Layout.Tests;

/// <summary>
/// Tests for <see cref="Visitors.EventVisitor"/>, exercised end-to-end via
/// <see cref="CSharpDocBuilder.BuildFromSource"/>. Spec § 5 (Allman accessor
/// block; <c>add</c>/<c>remove</c> indented +1). The simpler event-field shape
/// (<c>public event EventHandler X;</c>) is rendered by <see cref="Visitors.FieldVisitor"/>
/// and tested separately in <see cref="FieldVisitorTests"/>.
/// </summary>
public class EventVisitorTests
{
    private readonly DocRenderer _renderer
        = new();

    [Fact]
    public void Event_Modifiers_Are_Canonically_Ordered()
    {
        // The spec § 12 modifier order ranks `internal` before `protected`, so the idiomatic
        // `protected internal` becomes `internal protected`.
        var source
            = """public class C { protected internal event System.EventHandler Click { add { } remove { } } }""";

        Assert.Equal(
            "public class C\n{\n    internal protected event System.EventHandler Click\n    {\n        add\n        {\n        }\n        remove\n        {\n        }\n    }\n}\n",
            Render(
                source));
    }

    [Fact]
    public void Event_With_Attribute_Renders_Attribute_On_Line_Above()
    {
        var source
            = """public class C { [Test] public event System.EventHandler Click { add { } remove { } } }""";

        Assert.Equal(
            "public class C\n{\n    [Test]\n    public event System.EventHandler Click\n    {\n        add\n        {\n        }\n        remove\n        {\n        }\n    }\n}\n",
            Render(
                source));
    }

    [Fact]
    public void Event_With_Empty_Add_Remove_Renders_Multi_Line_Allman()
    {
        var source
            = """public class C { public event System.EventHandler Click { add { } remove { } } }""";

        Assert.Equal(
            "public class C\n{\n    public event System.EventHandler Click\n    {\n        add\n        {\n        }\n        remove\n        {\n        }\n    }\n}\n",
            Render(
                source));
    }

    [Fact]
    public void Event_With_Statements_In_Accessor_Renders_Through_BlockVisitor()
    {
        var source
            = """public class C { public event System.EventHandler Click { add { _ = value; } remove { } } }""";

        Assert.Equal(
            "public class C\n{\n    public event System.EventHandler Click\n    {\n        add\n        {\n            _\n                = value;\n        }\n        remove\n        {\n        }\n    }\n}\n",
            Render(
                source));
    }

    private string Render(
        string source)
        => _renderer
            .Render(
                CSharpDocBuilder.BuildFromSource(
                    source));
}
