using Csf.Domain;
using Xunit;

namespace Csf.Render.Tests;

public class DocRendererWhitespaceTests
{
    [Fact]
    public void Default_Renderer_Uses_Four_Spaces()
    {
        DocRenderer docRenderer
            = new();

        DocConcat docConcat
            = new(
                [
                    new DocText("a"),
                    new DocIndent(
                        1,
                        new DocConcat(
                            [
                                new DocLine(LineMode.Hard),
                                new DocText("b"),
                            ])),
                ]);

        Assert.Equal(
            "a\n    b",
            docRenderer.Render(docConcat));
    }
}
