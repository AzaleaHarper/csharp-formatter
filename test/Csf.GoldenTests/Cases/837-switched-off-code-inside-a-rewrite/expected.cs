namespace Library;

public class Shelf
{
    static
#if NATIVE
    extern
#endif
    public int Made;

    public static readonly
#if WIDE
    long
#else
    int
#endif
        Room
        = 2;

    private readonly List<int> _rows
        = new() {
#if WIDE
            5,
#endif
            };

    public bool Empty(
        object book)
    {
        return book ==
#if WIDE
            this
            || book ==
#endif
            null;
    }

    public void Fill(
        int row)
    {
        row
            = row +
#if WIDE
                5 *
#endif
                2;

        var next
            = row + 1 // .Next()
                ;

        Label(next);
    }

    public IEnumerable<int> High(
        int[] rows)
        => from row in rows
#if WIDE
            where row > 1
#endif
            select row + 1;

    public string Label(
        int row)
    {
        return "row "
            +
#if WIDE
                "wide "
            +
#endif
                row
            + "!";
    }
}
