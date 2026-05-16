using Csf.Layout;
using Csf.Render;
using Xunit;

namespace Csf.Layout.Tests.Visitors;

public sealed class IsPatternSpacingTests
{
    [Fact]
    public void Keeps_Space_After_Is_Before_Typed_Recursive_Pattern()
    {
        const string source = """
            class C
            {
                bool F(object model)
                    => model is INullableEncryptedModel { Encrypted: true };
            }
            interface INullableEncryptedModel { bool Encrypted { get; } }
            """;
        string formatted = new DocRenderer().Render(CSharpDocBuilder.BuildFromSource(source));
        Assert.DoesNotContain("isINullableEncryptedModel", formatted);
        Assert.Contains("is INullableEncryptedModel", formatted);
    }

    [Fact]
    public void Untyped_Recursive_Pattern_Still_Chops_Without_Trailing_Space()
    {
        const string source = """
            class C
            {
                bool F(object model)
                    => model is { ToString.Length: > 0 };
            }
            """;
        string formatted = new DocRenderer().Render(CSharpDocBuilder.BuildFromSource(source));
        // The chopping pattern leads with a newline — `is` must NOT have a dangling
        // trailing space on the previous line.
        Assert.DoesNotContain("is \n", formatted);
    }
}
