using Csf.Domain;
using Xunit;

namespace Csf.Render.Tests;

/// <summary>
/// Atoms break last: a <see cref="DocFirstFit"/> trial whose preferred form fits the width
/// only by breaking an atom join (<see cref="DocGroup.IsAtomJoin"/>) writes its fallback when
/// that fits and breaks none. The width still comes first, and an atom join broken in a form
/// that was rolled back does not count against the form written.
/// </summary>
public sealed class DocRendererAtomJoinTests
{
    private readonly DocRenderer _renderer
        = new(
            indentWidth: 4,
            maxLineLength: 80);

    [Fact]
    public void A_Fallback_Past_The_Width_Does_Not_Win_By_Keeping_Its_Atoms()
        => Assert.Equal(
            "broke",
            _renderer.Render(
                new DocFirstFit(
                    Preferred: AtomTooLongToJoin(),
                    Fallback: new DocText(
                        Text(
                            'f',
                            90)))));

    [Fact]
    public void A_Fallback_Within_The_Width_Wins_Over_A_Preferred_Form_Past_It_Though_It_Breaks_An_Atom()
        => Assert.Equal(
            "broke",
            _renderer.Render(
                new DocFirstFit(
                    Preferred: new DocText(
                        Text(
                            'p',
                            90)),
                    Fallback: AtomTooLongToJoin())));

    [Fact]
    public void A_Form_That_Fits_Only_By_Breaking_An_Atom_Gives_Way_To_One_That_Keeps_It()
        => Assert.Equal(
            "f",
            _renderer.Render(
                new DocFirstFit(
                    Preferred: AtomTooLongToJoin(),
                    Fallback: new DocText("f"))));

    [Fact]
    public void An_Atom_Broken_In_A_Form_Rolled_Back_Does_Not_Count_For_The_Enclosing_Trial()
        => Assert.Equal(
            "i",
            _renderer.Render(
                new DocFirstFit(
                    Preferred: new DocFirstFit(
                        Preferred: AtomTooLongToJoin(),
                        Fallback: new DocText("i")),
                    Fallback: new DocText("o"))));

    [Fact]
    public void An_Atom_Broken_In_The_Form_Put_Back_Counts_For_The_Enclosing_Trial()
        => Assert.Equal(
            "o",
            _renderer.Render(
                new DocFirstFit(
                    Preferred: new DocFirstFit(
                        Preferred: AtomTooLongToJoin(),
                        Fallback: new DocText(
                            Text(
                                'i',
                                90))),
                    Fallback: new DocText("o"))));

    [Fact]
    public void Where_Both_Forms_Break_An_Atom_The_Preferred_One_Is_Written()
        => Assert.Equal(
            "broke",
            _renderer.Render(
                new DocFirstFit(
                    Preferred: AtomTooLongToJoin(),
                    Fallback: new DocConcat(
                        [
                            AtomTooLongToJoin(),
                            new DocText("f"),
                        ]))));

    // An atom join whose joined form passes 80 columns, so it breaks.
    private static DocGroup AtomTooLongToJoin()
        => new(
            Inner: new DocIfBreak(
                WhenBroken: new DocText("broke"),
                WhenFlat: new DocText(
                    Text(
                        'a',
                        90))),
            IsAtomJoin: true);

    private static string Text(
        char letter,
        int width)
        => new(
            letter,
            width);
}
