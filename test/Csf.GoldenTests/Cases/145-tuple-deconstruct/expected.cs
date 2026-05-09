public class C
{
    public void M()
    {
        var (
            a,
            b) = Find();
    }

    public (int, int) Find()
    {
        return (
            1,
            2);
    }
}
