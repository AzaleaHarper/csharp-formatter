public class C
{
    public void M(
        int[] arr)
    {
        if (!(arr is
            [
                1,
                2,
                _,
            ]))
        {
            return;
        }

        Use();
    }

    public void Use() { }
}
