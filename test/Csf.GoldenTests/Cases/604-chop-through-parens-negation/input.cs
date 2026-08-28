namespace Foo;

public class Bar
{
    public bool IsProd;
    public bool IsAccepting;

    private bool M(Bar x)
    {
        return (!x.IsProd || x.IsAccepting);
    }

    private void N(bool required, bool has)
    {
        while (!(required && !has))
        {
            M(this);
        }
    }
}
