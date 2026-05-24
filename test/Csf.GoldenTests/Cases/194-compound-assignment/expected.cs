public class C
{
    private int n;

    public void M(
        int[] a,
        int i,
        int step,
        int x,
        int y)
    {
        var total
            = 0;

        total
            += step;

        n
            *= 2;

        a[i]
            = a[i] + 1;

        x
            = y - x;
    }
}
