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
                    new DocText(
                        "a"),
                    new DocIndent(
                        1,
                        new DocConcat(
                            [
                                new DocLine(
                                    LineMode.Hard),
                                new DocText(
                                    "b"),
                            ])),
                ]);

        Assert
            .Equal(
                "a\n    b",
                docRenderer
                    .Render(
                        docConcat));
    }

    [Fact]
    public void IndentSize_Two_Uses_Two_Spaces_Per_Level()
    {
        DocRenderer docRenderer
            = new(
                indentWidth: 2);

        DocConcat docConcat
            = new(
                [
                    new DocText(
                        "a"),
                    new DocIndent(
                        1,
                        new DocConcat(
                            [
                                new DocLine(
                                    LineMode.Hard),
                                new DocText(
                                    "b"),
                            ])),
                ]);

        Assert
            .Equal(
                "a\n  b",
                docRenderer
                    .Render(
                        docConcat));
    }

    [Fact]
    public void IndentStyle_Tab_Uses_One_Tab_Per_Indent_Level()
    {
        DocRenderer docRenderer
            = new(
                indentStyle: IndentStyle.Tab);

        DocConcat docConcat
            = new(
                [
                    new DocText(
                        "a"),
                    new DocIndent(
                        2,
                        new DocConcat(
                            [
                                new DocLine(
                                    LineMode.Hard),
                                new DocText(
                                    "b"),
                            ])),
                ]);

        Assert
            .Equal(
                "a\n\t\tb",
                docRenderer
                    .Render(
                        docConcat));
    }

    [Fact]
    public void IndentStyle_Tab_Uses_Tab_Per_Level()
    {
        DocRenderer docRenderer
            = new(
                indentStyle: IndentStyle.Tab);

        DocConcat docConcat
            = new(
                [
                    new DocText(
                        "a"),
                    new DocIndent(
                        1,
                        new DocConcat(
                            [
                                new DocLine(
                                    LineMode.Hard),
                                new DocText(
                                    "b"),
                            ])),
                ]);

        Assert
            .Equal(
                "a\n\tb",
                docRenderer
                    .Render(
                        docConcat));
    }
}
