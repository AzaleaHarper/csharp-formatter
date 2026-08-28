using Csf.Render;
using Xunit;

namespace Csf.Layout.Tests.Visitors;

public sealed class ForEachVariableStatementTests
{
    [Fact]
    public void Formats_Tuple_Deconstructing_Foreach()
    {
        const string source
            = """
            class C
            {
                void F(System.Collections.Generic.IEnumerable<(int, int)> pairs)
                {
                    foreach ((var a, var b) in pairs)
                    {
                        System.Console.WriteLine(a + b);
                    }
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
                "foreach ((var a, var b) in pairs)",
                formatted);
    }
}
