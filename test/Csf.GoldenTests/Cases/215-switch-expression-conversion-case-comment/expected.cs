public class C
{
    public int M(
        object node)
    {
        return node switch
        {
            // a string node
            string s =>
                s
                    .Length,
            // the fallback
            _ => 0,
        };
    }
}
