using System;
using System.Runtime.InteropServices;

internal static class Interop
{
    private static volatile bool stopping;

    private static volatile int ticks;

    public static dynamic Describe(
        dynamic value)
    {
        var doubled
            = value * 2;

        stopping
            = true;

        ticks++;

        return doubled
            .ToString()
            + GetPid()
            + strlen(
                "x")
            + stopping
            + ticks;
    }

    [DllImport(
        "libc",
        EntryPoint = "getpid")]
    private extern static int GetPid();

    [DllImport("libc")]
    private extern static IntPtr strlen(
        string text);

    public static unsafe int Sizes()
    {
        return sizeof(int)
            + sizeof(decimal)
            + sizeof(Guid)
            + sizeof(nint);
    }
}
