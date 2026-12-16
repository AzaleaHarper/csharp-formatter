using System;

unsafe static class Callbacks
{
    private static delegate*<int, int> twice = &Twice; private static delegate* unmanaged[Cdecl]<int, void> native;
    private static int Twice(int x) => x * 2;
    public static int Apply(delegate*<int,int> f, int value){ return f(value); }
    public static void Use()
    {
        delegate*<int, int> local = &Twice; int result = Apply(local, 21) + twice(1);
        delegate* unmanaged[Cdecl]<int, void> copy = native;
        Console.WriteLine(result + (copy == native ? 1 : 0));
    }
}
