internal static class M
{
    public static int Classify(
        int n)
        => n switch
        {
            0 => 100, // first arm note
            1 => 200, // second arm note
            _ => 0,
        };
}
