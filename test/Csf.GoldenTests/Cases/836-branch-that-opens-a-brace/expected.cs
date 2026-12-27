namespace Library;

public class Shelf
{
    static public void Fill(
        bool wide,
        bool high)
    {
#if WIDE
        if (wide)
        {
#else
        if (high)
        {
#endif
            Add(
                1,
                2);
        }
    }
}
