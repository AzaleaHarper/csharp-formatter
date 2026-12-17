// `for (;;)` has no clause to give a line to and stays inline (spec § 3); a header with any
// clause chops, an empty clause included.
public class Forever
{
    public void Run()
    {
        for (;;)
        {
            Step();
        }

        for (;;)
        {
        }

        for (;;)
        {
            Step();
        }

        for (
            ;
            ;
            i++)
        {
        }
    }
}
