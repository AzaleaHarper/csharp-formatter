public class C
{
    public void BlockThenReturns(
        bool c)
    {
        if (c)
        {
            Log();

            return;
        }

        Process();
    }

    public int BothReturn(
        bool c,
        int x,
        int y)
    {
        if (c)
        {
            return x;
        }

        return y;
    }

    public void DoWork() { }

    public void KeepsEmptyElse(
        bool c)
    {
        if (c)
        {
            return;
        }
        else
        {
        }
    }

    public int KeepsWhenThenFallsThrough(
        bool c,
        bool d)
    {
        if (c)
        {
            if (d)
            {
                return 1;
            }
        }
        else
        {
            return 2;
        }

        return 3;
    }

    public void Log() { }

    public void Process() { }

    public void ThrowThenUnbracedElse(
        bool ok)
    {
        if (!ok)
        {
            throw new System.Exception();
        }

        DoWork();
    }
}
