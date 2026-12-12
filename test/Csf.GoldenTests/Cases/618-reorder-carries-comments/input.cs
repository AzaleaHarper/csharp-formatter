namespace Foo;

public class Widget
{
    public int Configure(
        int width, // the width
        int height, /* inline */ int depth, // the depth
        // about legacy
        bool legacy,
        int alpha) // after the list
    {
        return width + height + depth + alpha + (legacy ? 1 : 0);
    }

    public int Use()
    {
        return Configure(
            1, // one
            2,
            3, // three
            true,
            0);
    }
}
