internal static class Walker
{
    public static int Depth(
        int[] values)
    {
        int Outer(
            int start)
        {
            int Inner(
                int i)
            {
                static int Innermost(
                    int x)
                    => x + 1;

                return i >= values.Length
                    ? 0
                    : Innermost(
                        Inner(
                            i + 1));
            }

            return Inner(
                start);
        }

        static int Twice(
            int n)
        {
            int Helper(
                int m)
                => m * 2;

            return Helper(
                n);
        }

        return Outer(
            0)
            + Twice(
                values.Length);
    }
}
