using Csf.Domain;
using Csf.Render;
using Xunit;

namespace Csf.Layout.Tests;

/// <summary>
/// Tests for <see cref="BlankLineNormalizer"/>. Spec § 4.8 — max one consecutive
/// blank line anywhere. Plan 2 / Task 23.
/// </summary>
/// <remarks>
/// The canonical visitor call pattern for inserting a blank line between two
/// declarations / statements is <c>[content, DocBlankLine, DocLine(Hard), nextContent]</c>;
/// the blank emits the inter-section newline at clamped-zero indent, and the
/// subsequent hard line re-applies the surrounding indent. These tests use that
/// canonical shape to exercise the normalizer.
/// </remarks>
public class BlankLineNormalizerTests
{
    private readonly DocRenderer _renderer
        = new();

    [Fact]
    public void Adjacent_Blank_Lines_Collapse_To_One()
    {
        DocConcat docConcat
            = new(
                [
                    new DocText(
                        "a"),
                    DocBlankLine.Instance,
                    DocBlankLine.Instance,
                    DocBlankLine.Instance,
                    new DocLine(
                        LineMode.Hard),
                    new DocText(
                        "b"),
                ]);

        var doc
            = BlankLineNormalizer
                .Normalize(
                    docConcat);

        Assert
            .Equal(
                "a\n\nb",
                _renderer
                    .Render(
                        doc));
    }

    [Fact]
    public void Blanks_Separated_By_Real_Content_Both_Survive()
    {
        DocConcat docConcat
            = new(
                [
                    new DocText(
                        "a"),
                    DocBlankLine.Instance,
                    new DocLine(
                        LineMode.Hard),
                    new DocText(
                        "b"),
                    DocBlankLine.Instance,
                    new DocLine(
                        LineMode.Hard),
                    new DocText(
                        "c"),
                ]);

        var doc
            = BlankLineNormalizer
                .Normalize(
                    docConcat);

        Assert
            .Equal(
                "a\n\nb\n\nc",
                _renderer
                    .Render(
                        doc));
    }

    [Fact]
    public void Empties_Between_Blanks_Do_Not_Reset_Collapse()
    {
        DocConcat docConcat
            = new(
                [
                    new DocText(
                        "a"),
                    DocBlankLine.Instance,
                    DocEmpty.Instance,
                    DocBlankLine.Instance,
                    new DocLine(
                        LineMode.Hard),
                    new DocText(
                        "b"),
                ]);

        var doc
            = BlankLineNormalizer
                .Normalize(
                    docConcat);

        Assert
            .Equal(
                "a\n\nb",
                _renderer
                    .Render(
                        doc));
    }

    [Fact]
    public void Recurses_Into_Indent()
    {
        DocIndent docIndent
            = new(
                1,
                new DocConcat(
                    [
                        new DocText(
                            "a"),
                        DocBlankLine.Instance,
                        DocBlankLine.Instance,
                        new DocLine(
                            LineMode.Hard),
                        new DocText(
                            "b"),
                    ]));

        var doc
            = BlankLineNormalizer
                .Normalize(
                    docIndent);

        Assert
            .Equal(
                "a\n\n    b",
                _renderer
                    .Render(
                        doc));
    }

    [Fact]
    public void Single_Blank_Line_Survives()
    {
        DocConcat docConcat
            = new(
                [
                    new DocText(
                        "a"),
                    DocBlankLine.Instance,
                    new DocLine(
                        LineMode.Hard),
                    new DocText(
                        "b"),
                ]);

        var doc
            = BlankLineNormalizer
                .Normalize(
                    docConcat);

        Assert
            .Equal(
                "a\n\nb",
                _renderer
                    .Render(
                        doc));
    }
}
