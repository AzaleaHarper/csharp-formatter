namespace Foo;

public class Bar
{
    public bool Ready;

    private int? M(
        Bar? x)
    {
        return x is Bar b
            && b
                .Ready
            ? 1
            : null;
    }
}
