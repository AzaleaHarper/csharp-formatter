public class C
{
    public void M(
        Point existing)
    {
        var moved
            = existing with
            {
                X = 5,
                Y = 6,
            };
    }
}
