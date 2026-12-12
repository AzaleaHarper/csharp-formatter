using Xunit;

namespace Csf.Domain.Tests;

public sealed class LineEndingsTests
{
    [Theory]
    [InlineData(
        "",
        LineEndingStyle.None)]
    [InlineData(
        "class C { }",
        LineEndingStyle.None)]
    [InlineData(
        "a\nb\n",
        LineEndingStyle.Lf)]
    [InlineData(
        "a\r\nb\r\n",
        LineEndingStyle.Crlf)]
    [InlineData(
        "a\r\nb",
        LineEndingStyle.Crlf)]
    [InlineData(
        "a\r\nb\nc\r\n",
        LineEndingStyle.Mixed)]
    [InlineData(
        "a\nb\r\n",
        LineEndingStyle.Mixed)]
    [InlineData(
        "a\rb\r\n",
        LineEndingStyle.Mixed)]
    [InlineData(
        "a\r",
        LineEndingStyle.Mixed)]
    [InlineData(
        "a\n\r",
        LineEndingStyle.Mixed)]
    public void Detect_Names_The_Files_Own_Line_Endings(
        string text,
        LineEndingStyle expected)
        => Assert
            .Equal(
                expected,
                LineEndings
                    .Detect(
                        text));

    [Theory]
    [InlineData(
        LineEndingStyle.Crlf,
        LineEnding.Lf,
        LineEnding.Crlf)]
    [InlineData(
        LineEndingStyle.Lf,
        LineEnding.Crlf,
        LineEnding.Lf)]
    [InlineData(
        LineEndingStyle.None,
        LineEnding.Crlf,
        LineEnding.Crlf)]
    [InlineData(
        LineEndingStyle.None,
        LineEnding.Lf,
        LineEnding.Lf)]
    public void Effective_Keeps_The_Files_Own_And_Uses_The_Setting_Only_Without_Line_Breaks(
        LineEndingStyle style,
        LineEnding configured,
        LineEnding expected)
        => Assert
            .Equal(
                expected,
                LineEndings
                    .Effective(
                        configured,
                        style));

    [Theory]
    [InlineData(
        "a\nb\n",
        LineEndingStyle.Lf)]
    [InlineData(
        "class C { }",
        LineEndingStyle.None)]
    public void ForPipeline_Leaves_Other_Files_Alone(
        string text,
        LineEndingStyle style)
        => Assert
            .Same(
                text,
                LineEndings
                    .ForPipeline(
                        style,
                        text));

    [Fact]
    public void ForPipeline_Turns_Crlf_Into_Lf_One_To_One()
    {
        const string Crlf
            = "/// <summary>\r\n/// Doc.\r\n/// </summary>\r\nvar s = @\"one\r\ntwo\";\r\n";

        var pipelineText
            = LineEndings
                .ForPipeline(
                    LineEndingStyle.Crlf,
                    Crlf);

        Assert
            .DoesNotContain(
                '\r',
                pipelineText);

        // Restoring CRLF gives back every byte, the string's contents included.
        Assert
            .Equal(
                Crlf,
                pipelineText
                    .Replace(
                        "\n",
                        "\r\n"));
    }
}
