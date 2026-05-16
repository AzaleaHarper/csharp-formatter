public class C
{
    public void M(
        object x)
    {
        if (!(x is not null))
        {
            return;
        }
        Use(
            x);
    }

    public void Use(
        object o)
    {
    }
}
