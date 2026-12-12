namespace Foo;

public class Settings
{
    /// <summary>The sizes, in pixels.</summary>
    [System.Obsolete] // kept for old callers
    private int _height
        = 2; // the height

    /* width: */
    [System.Obsolete]
    private int _width
        = 1; // the width

    /// <summary>The value.</summary>
    // and a note
    [System.Obsolete] // why
    // the second attribute
    [System.CLSCompliant(false)] // after the list
    public int Value { get; set; }

    public int Sum()
    {
        // above
        var first
            = 1;

        /* second: */
        var second
            = 2; // after

        var third
            = 3; // the third

        // the fourth
        var fourth
            = 4; // the last

        return first
            + second
            + third
            + fourth
            + _height
            + _width;
    }
}
