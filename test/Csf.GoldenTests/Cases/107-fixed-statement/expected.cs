public unsafe class C
{
    public void M()
    {
        int[] a = new int[1];

        fixed (int* p = &a[0])
        {
            Use(
                p);
        }
    }
}
