namespace Foo;

// The code of an inactive #if branch is formatted too (spec § 4.14), each branch under
// a symbol set that turns it on; a string literal in it is kept as written.
public class Settings
{
#if LEGACY
    public const string Banner
        = @"
 ___
|   |


";

    public int Old()
    {
        return 1;
    }
#else
    public const string Banner
        = "";
#endif
    public void Current()
    {
#if NEVER
        var unused
            = 1;

        var other
            = 2;
#endif
    }
}
