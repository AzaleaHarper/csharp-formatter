internal class Square
{
    private int this[
        int i]
    {
        get
        {
            return i;
        }
            => i;
    }
        => i;

    private double Side { get; set; }
#if WIDE
    private double Area()
#endif
        => Side * Side;

    private int Count()
    {
        return 1;
    }
        => 2;
}
