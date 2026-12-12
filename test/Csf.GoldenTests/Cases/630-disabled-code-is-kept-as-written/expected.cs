namespace Foo;

// The code of an inactive #if branch is kept exactly as written: its blank lines, the
// blank lines next to its directives and its layout, since it may hold a string literal.
public class Settings
{
#if LEGACY

    public const string Banner = @"
 ___
|   |


";



    public int Old() {return 1;}

#else
    public const string Banner
        = "";
#endif
    public void Current()
    {
#if NEVER
        var unused = 1;


        var other = 2;
#endif
    }
}
