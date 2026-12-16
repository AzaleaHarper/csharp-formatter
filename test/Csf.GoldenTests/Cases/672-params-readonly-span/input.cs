using System;
using System.Collections.Generic;

static class Joiner
{
    public static string Join(string separator, params ReadOnlySpan<string> parts){ return string.Join(separator, parts.ToArray()); }
    public static int Count(params Span<int> values) => values.Length;
    public static int Total(params IEnumerable<int> values) { int t = 0; foreach (var v in values) t += v; return t; }
    public static void Use()
    {
        var joined = Join(", ", "a", "b", "c"); var count = Count(1,2,3); var total = Total(4, 5);
        Console.WriteLine(joined + count + total);
    }
}
