using System;
using System.Collections.Generic;
using System.Globalization;

namespace Foo;

public class Bar
{
    private readonly HashSet<string> _names = [with(StringComparer.OrdinalIgnoreCase), "a"];

    public HashSet<string> Inline => [with(StringComparer.OrdinalIgnoreCase), "a"];

    public void M(IEnumerable<string> rest, bool flag)
    {
        List<int> sized = [with(capacity: 10)];
        Dictionary<string, int> two = [with(3, StringComparer.Create(CultureInfo.InvariantCulture, true))];
        HashSet<string> spread = [with (StringComparer.Ordinal), "x", ..rest];
        Use([with(StringComparer.Ordinal), "x"]);
        HashSet<string> picked = flag ? [with(StringComparer.Ordinal), "x"] : [];
        HashSet<string> commented =
        [
            // comparer first
            with(StringComparer.Ordinal), // trailing
            "x",
        ];
    }

    private void Use(HashSet<string> names) { }

    private static readonly IEqualityComparer<string> C = StringComparer.Ordinal;

    private static int Count(HashSet<string> names) => names.Count;

    private static bool Has(HashSet<string> names) => names.Count > 0;

    public int Binary(IEnumerable<string> rest) => Count([with(C), ..rest]) + Count([with(C)]);

    public bool Logical() => Count([with(C), "a"]) > 0 && Has([with(C)]);

    public string Concat() => "n=" + Count([with(C), "a"]);

    public int Checked() => checked(Count([with(C), "a"]) + 1);

    public int Thrown(bool f) => f ? 1 : throw new ArgumentException(Count([with(C), "a"]).ToString(CultureInfo.InvariantCulture));

    public IEnumerable<HashSet<string>> Yielded()
    {
        yield return [with(C), "a"];
    }
}
