public unsafe class C
{
    public void M()
    {
        var a
            = new int[1];

        fixed (int* p = &a[0])
        {
            Use(
                p);
        }
    }
}
