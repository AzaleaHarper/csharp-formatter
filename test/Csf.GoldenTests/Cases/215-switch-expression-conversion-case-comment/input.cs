public class C
{
    public int M(object node)
    {
        switch (node)
        {
            // a string node
            case string s:
                return s.Length;
            // the fallback
            default:
                return 0;
        }
    }
}
