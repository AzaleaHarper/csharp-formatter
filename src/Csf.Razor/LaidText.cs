using System.Collections.Immutable;
using System.Text;

namespace Csf.Razor;

/// <summary>
/// Text put together from pieces without copying them: a page as deep as it is long would
/// otherwise be copied once for each element around it. What the layout asks of a text, where
/// its first and last line end, is known without reading it.
/// </summary>
internal sealed class LaidText
{
    private readonly ImmutableArray<LaidText> _pieces
        = [];

    private readonly string _text
        = "";

    private LaidText(
        string text)
    {
        _text
            = text;

        var firstBreak
            = text.IndexOf(
                '\n',
                StringComparison.Ordinal);

        IsTall
            = firstBreak >= 0;

        FirstLineLength
            = IsTall
            ? firstBreak
            : text.Length;

        LastLineLength
            = text.Length
            - text.LastIndexOf('\n')
            - 1;
    }

    private LaidText(
        ImmutableArray<LaidText> pieces)
    {
        _pieces
            = pieces;

        foreach (var piece in pieces)
        {
            if (!IsTall)
            {
                FirstLineLength
                    += piece.FirstLineLength;
            }

            LastLineLength
                = piece.IsTall
                ? piece.LastLineLength
                : LastLineLength + piece.LastLineLength;

            IsTall
                |= piece.IsTall;
        }
    }

    public int FirstLineLength { get; }

    public bool IsEmpty
        => !IsTall
        && FirstLineLength == 0;

    public bool IsTall { get; }

    public int LastLineLength { get; }

    public static implicit operator LaidText(
        string text)
        => new(text);

    public static LaidText Of(
        params ImmutableArray<LaidText> pieces)
        => new(pieces);

    public override string ToString()
    {
        StringBuilder text
            = new();

        Stack<LaidText> open
            = new(
                [
                    this,
                ]);

        while (open.TryPop(out var next))
        {
            text.Append(next._text);

            for (var index
                     = next
                         ._pieces
                         .Length
                     - 1;
                 index >= 0;
                 index--)
            {
                open.Push(next._pieces[index]);
            }
        }

        return text.ToString();
    }
}
