public class C
{
    public int M(
        int[] xs)
    {
        return xs
            .Select(
                y => (
                    y,
                    y)) // See below
            .Min()
            .Item1;
    }
}
