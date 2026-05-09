public class C
{
    public void M()
    {
        try
        {
            DoIt();
        }
        catch (System.ArgumentException ex)
        {
            HandleArg(
                ex);
        }
        catch (System.Exception ex)
        {
            HandleAny(
                ex);
        }
        finally
        {
            Cleanup();
        }
    }
}
