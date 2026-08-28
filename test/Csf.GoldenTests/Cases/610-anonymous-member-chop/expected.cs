namespace Foo;

public class Bar
{
    public string Fallback
        = "x";

    private object M(
        Bar f)
    {
        return new
        {
            DisplayName
                = f
                    .GetName()
                    ?? f
                        .Fallback,
            Simple = f.Fallback,
        };
    }
}
