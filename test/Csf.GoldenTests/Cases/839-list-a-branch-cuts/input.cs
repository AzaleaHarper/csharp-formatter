using System;

namespace Library;

[Serializable, Obsolete]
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

    private int _d =
#if WIDE
        1 +
#endif
        4, _e = 5;

    public void Fill()
    {
        int a = 1, b
#if WIDE
            = 2
#endif
            ;
    }
}
