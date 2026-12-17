namespace Orchard;

public class Harvest
{
    private readonly int _baskets
        = 3;

    public int Baskets
        => _baskets;

    public int Weigh(
        int apples)
    {
        return Scale(
            apples)
            + _baskets;
    }

    private static int Scale(
        int apples)
    {
        return apples * 2;
    }
}
