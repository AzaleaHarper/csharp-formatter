using Csf.Render;
using Xunit;

namespace Csf.Layout.Tests.Visitors;

public sealed class AccessorAttributeTests
{
    [Fact]
    public void Renders_Attribute_On_Own_Line_Above_Accessor()
    {
        // Plan 4 Task 24e rule 5: an accessor-level attribute renders on the line
        // ABOVE the accessor keyword, like a member attribute — not inline. Its
        // presence forces the accessor list into the multi-line shape.
        const string source
            = """
            class C
            {
                public int X { [System.Obsolete] get; set; }
            }
            """;

        var formatted
            = new DocRenderer()
                .Render(
                    CSharpDocBuilder
                        .BuildFromSource(
                            source));

        Assert
            .Contains(
                "[System.Obsolete]\n        get;",
                formatted);

        Assert
            .Contains(
                "set;",
                formatted);
    }
}
