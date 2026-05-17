public class C
{
    public string M(
        int x)
    {
        return x switch
        {
            // own-line comment above the first arm
            1 => "a",
            // own-line comment above a middle arm
            2 => "b",
            _ => "c",
        };
    }
}
