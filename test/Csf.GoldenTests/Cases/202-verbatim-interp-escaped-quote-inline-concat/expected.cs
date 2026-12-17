public class C
{
    public string M(
        string key,
        string val)
    {
        return Wrap(
            "{"
                + @$"""{key}"":{val},"
                + "}");
    }

    private static string Wrap(
        string s)
        => s;
}
