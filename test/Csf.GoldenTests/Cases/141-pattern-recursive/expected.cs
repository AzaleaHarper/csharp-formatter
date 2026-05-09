public class C
{
    public void M(
        object request)
    {
        if (request is 
                {
                    X: 1,
                    Y: 2
                })
        {
            Process();
        }
    }

    public void Process()
    {
    }
}
