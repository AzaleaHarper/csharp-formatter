public class C
{
    public string M(
        string a,
        string b)
    {
        var path
            = System.IO.Path.Combine(
                a,
                b
#if DEBUG
                    ?? "debug");
#elif RELEASE
                    ?? "release");
#endif

        return path;
    }
}
