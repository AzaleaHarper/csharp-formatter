public class C
{
    public int M(
        object node)
    {
        switch (node)
        {
            // a string node
            case string s:
            {
                Use(
                    s);

                return s
                    .Length;
            }
            // the fallback
            default:
            {
                return 0;
            }
        }
    }

    private void Use(
        object o) { }
}
