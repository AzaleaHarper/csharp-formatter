using System.Collections.Generic;

public class C
{
    public IEnumerable<string> M(
        string ext,
        IEnumerable<string> names)
    {
        foreach (var name in Filter(
            names,
            $"*{ext}"))
        {
            yield return name;
        }
    }

    private static IEnumerable<string> Filter(
        IEnumerable<string> names,
        string pattern)
        => names;
}
