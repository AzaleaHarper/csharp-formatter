public class C
{
    public void M()
    {
        object gate
            = new();

        lock (gate)
        {
            DoIt();
        }
    }
}
