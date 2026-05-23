public class C
{
    public int M(
        int n)
    {
        switch (n)
        {
            case 1:
            {
                var doubled
                    = n * 2;

                return doubled;
            }
            default:
            {
                return 0;
            }
        }
    }
}
