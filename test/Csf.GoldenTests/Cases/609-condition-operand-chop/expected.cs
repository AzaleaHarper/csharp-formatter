namespace Foo;

public class Bar
{
    public bool Ready;

    private void M(
        Bar events,
        string hash,
        int stamp)
    {
        if (events
                .Ready
            && CanGovern(
                events,
                hash,
                stamp,
                new Options(
                    1)))
        {
            N(
                events);
        }
    }
}
