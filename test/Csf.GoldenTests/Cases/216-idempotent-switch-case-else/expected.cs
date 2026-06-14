public class C
{
    public int M(
        object node)
    {
        switch (node)
        {
            case 1:
            {
                if (node is null)
                {
                    return -1;
                }

                Use(
                    node);

                return 0;
            }
            default:
            {
                return 2;
            }
        }
    }

    private void Use(
        object o) { }
}
