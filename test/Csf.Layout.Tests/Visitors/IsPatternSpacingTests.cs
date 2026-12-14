using Csf.Render;
using Xunit;

namespace Csf.Layout.Tests.Visitors;

public sealed class IsPatternSpacingTests
{
    [Fact]
    public void Keeps_Space_After_Is_Before_Typed_Recursive_Pattern()
    {
        const string source
            = """
            class C
            {
                bool F(object model)
                    => model is INullableVersionedModel { Encrypted: true };
            }
            interface INullableVersionedModel { bool Encrypted { get; } }
            """;

        var formatted
            = new DocRenderer()
                .Render(
                    CSharpDocBuilder
                        .BuildFromSource(
                            source));

        Assert
            .DoesNotContain(
                "isINullableVersionedModel",
                formatted);

        Assert
            .Contains(
                "is INullableVersionedModel",
                formatted);
    }

    [Fact]
    public void Typed_List_Pattern_Chops_One_Element_Per_Line()
    {
        // Plan 4 Task 24g gap 3: `value is int[] [1, 2, ..]` — a list pattern in a
        // typed position — chops its element list one element per line.
        const string source
            = """
            class C
            {
                bool F(object value)
                {
                    if (value is int[] [1, 2, ..])
                    {
                        return true;
                    }
                    return false;
                }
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
                "is int[]\n",
                formatted);

        Assert
            .Contains(
                "            [\n                1,\n                2,\n                ..\n            ])",
                formatted);
    }

    [Fact]
    public void Untyped_Recursive_Pattern_Still_Chops_Without_Trailing_Space()
    {
        const string source
            = """
            class C
            {
                bool F(object model)
                    => model is { ToString.Length: > 0 };
            }
            """;

        var formatted
            = new DocRenderer()
                .Render(
                    CSharpDocBuilder
                        .BuildFromSource(
                            source));

        // The chopping pattern leads with a newline — `is` must NOT have a dangling
        // trailing space on the previous line.
        Assert
            .DoesNotContain(
                "is \n",
                formatted);
    }
}
