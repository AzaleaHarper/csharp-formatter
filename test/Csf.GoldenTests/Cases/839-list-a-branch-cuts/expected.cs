using System;

namespace Library;

[Serializable]
[Obsolete]
[
#if WIDE
    CLSCompliant(true),
#endif
    Obsolete("x")]
public class Shelf
{
    private int _a = 1,
#if WIDE
        _b = 2,
#endif
        _c = 3;

    private int _d
        =
#if WIDE
            1 +
#endif
            4;

    private int _e
        = 5;

    public void Fill()
    {
        var a
            = 1;

        int b
#if WIDE
            = 2
#endif
            ;
    }
}
