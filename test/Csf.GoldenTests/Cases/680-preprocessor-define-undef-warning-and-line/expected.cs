#define TRACE
#undef VERBOSE
#define FEATURE
using System;

internal class Directives
{
    public void Run(
        int n)
    {
#if TRACE
        Console
            .WriteLine(
                "trace"); // active
#endif
#if VERBOSE
        Console.WriteLine("verbose");
#elif FEATURE
        Console
            .WriteLine(
                "feature");
#else
        Console.WriteLine("plain");
#endif
#warning Run is a placeholder
#line 200 "Generated.cs"
        var doubled
            = n * 2;
#line default
#line hidden
        Console
            .WriteLine(
                doubled);
#line default
    }
}
