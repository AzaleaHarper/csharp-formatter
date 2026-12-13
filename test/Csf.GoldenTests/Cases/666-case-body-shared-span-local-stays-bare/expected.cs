public class Scanner
{
    public int Count(
        int code,
        int[] items)
    {
        switch (code)
        {
            case 1:
                System.Span<int> window
                    = items;

                return window
                    .Length;
            case 2:
                window
                    = items;

                return window.Length - 1;
            default:
                return 0;
        }
    }
}
