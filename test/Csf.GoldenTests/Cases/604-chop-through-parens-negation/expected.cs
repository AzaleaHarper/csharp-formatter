namespace Foo;

public class Bar
{
    public bool IsAccepting;

    public bool IsProd;

    private bool M(
        Bar x)
    {
        return !x
            .IsProd
            || x
                .IsAccepting;
    }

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
}
