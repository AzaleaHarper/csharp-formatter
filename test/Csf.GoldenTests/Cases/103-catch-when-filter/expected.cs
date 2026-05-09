public class C
{
    public void M()
    {
        try
        {
            A();
        }
        catch (System.Exception ex) when (ex.InnerException != null)
        {
            B();
        }
    }
}
