namespace Foo;

public class Bar
{
    public bool IsAccepting;

    public bool IsProd;

    private void N(
        bool has,
        bool required)
    {
        while (!(required
            && !has))
        {
            M(
                this);
        }
    }

    private bool M(
        Bar x)
    {
        return !x
            .IsProd
            || x
                .IsAccepting;
    }
}
