public class C
{
    public int M(
        int state)
    {
        return state switch
        {
            0 =>
                10,
            1 =>
                20,
            _ =>
                throw new System.InvalidOperationException(),
        };
    }
}
