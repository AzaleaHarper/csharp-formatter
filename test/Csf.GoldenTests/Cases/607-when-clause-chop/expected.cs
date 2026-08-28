namespace Foo;

public class Bar
{
    public Bar? CurrentStep;

    public bool IsPeerDelete;

    public bool Ready;

    private int M(
        int command,
        Bar model)
    {
        return command switch
        {
            1 when model
                .CurrentStep is Bar step
                && model
                    .IsPeerDelete => 2,
            2 when model
                .Ready => 3,
            _ => 0,
        };
    }
}
