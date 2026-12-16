using System;
using System.Runtime.InteropServices;

static class Interop
{
    [DllImport("libc", EntryPoint = "getpid")] private static extern int GetPid();
    [DllImport("libc")] static extern IntPtr strlen(string text);
    private static volatile bool stopping; private static volatile int ticks;
    public static unsafe int Sizes() { return sizeof(int) + sizeof(decimal) + sizeof(Guid) + sizeof(nint); }
    public static dynamic Describe(dynamic value)
    {
        dynamic doubled = value*2; stopping = true; ticks++;
        return doubled.ToString() + GetPid() + strlen("x") + stopping + ticks;
    }
}
