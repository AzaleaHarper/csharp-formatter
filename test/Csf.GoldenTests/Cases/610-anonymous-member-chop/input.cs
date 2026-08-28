namespace Foo;

public class Bar
{
    private object M(Bar f)
    {
        return new
        {
            DisplayName = f.GetName() ?? f.Fallback,
            Simple = f.Fallback,
        };
    }

    public string Fallback = "x";
}
