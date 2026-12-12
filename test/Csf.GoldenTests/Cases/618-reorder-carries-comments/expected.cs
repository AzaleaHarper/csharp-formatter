namespace Foo;

public class Widget
{
    public int Configure(
        int alpha,
        /* inline */ int depth, // the depth
        int height,
        // about legacy
        bool legacy,
        int width // the width
        ) // after the list
    {
        return width
            + height
            + depth
            + alpha
            + (legacy
                ? 1
                : 0);
    }

    public int Use()
    {
        return Configure(
            0,
            3, // three
            2,
            true,
            1 // one
            );
    }
}
