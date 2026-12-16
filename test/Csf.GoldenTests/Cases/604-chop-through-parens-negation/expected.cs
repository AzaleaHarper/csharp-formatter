namespace Foo;

public class Bar
{
    public bool IsAccepting;

    public bool IsProd;

    private void N(
        bool required,
        bool has)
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
