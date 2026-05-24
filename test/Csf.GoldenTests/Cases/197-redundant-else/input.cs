public class C
{
    public int BothReturn(bool c, int x, int y)
    {
        if (c) return x; else return y;
    }

    public void BlockThenReturns(bool c)
    {
        if (c)
        {
            Log();
            return;
        }
        else
        {
            Process();
        }
    }

    public void ThrowThenUnbracedElse(bool ok)
    {
        if (!ok) throw new System.Exception(); else DoWork();
    }

    public int KeepsWhenThenFallsThrough(bool c, bool d)
    {
        if (c)
        {
            if (d) return 1;
        }
        else
        {
            return 2;
        }

        return 3;
    }

    public void KeepsEmptyElse(bool c)
    {
        if (c)
        {
            return;
        }
        else
        {
        }
    }

    public void DoWork() { }

    public void Log() { }

    public void Process() { }
}
