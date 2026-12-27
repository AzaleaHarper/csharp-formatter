namespace Library;

public class Shelf
{
    private int _rows
        =
#if WIDE
            5
#elif HIGH
            9
#endif
            ;

    public int Count(
        int a)
#if WIDE
        => a + 1;
#elif HIGH
    {
        return a;
    }
#endif

    public void Fill(
        int row)
    {
        Count(
            row
#if WIDE
                + 1);
#elif HIGH
            );
#endif

        Count(2);
    }
}
