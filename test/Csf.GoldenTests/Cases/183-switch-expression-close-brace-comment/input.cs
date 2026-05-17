public class C
{
    public string M(
        int x)
    {
        return x switch
        {
            1 => "a",
            _ => "b",
            // no default case, so missing values are a compile error
        };
    }
}
