public class C
{
    public void M(
        int x)
    {
        if (!(x is > 0
            and < 10))
        {
            return;
        }

        Use();
    }

    public void Use() { }
}
