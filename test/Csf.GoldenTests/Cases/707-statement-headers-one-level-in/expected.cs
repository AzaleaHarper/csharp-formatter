using System.Collections.Generic;
using System.Linq;

public class Headers
{
    public IEnumerable<int> Run(
        IEnumerable<int> sizes,
        string s,
        string name)
    {
        foreach (var size in Filter(
            sizes,
            1))
        {
        }

        foreach (var size in sizes
            .Where(
                x => x > 0))
        {
        }

        foreach (var (a, b) in Pairs(
            s,
            1))
        {
        }

        using (var r
            = Open(
                s,
                1))
        {
        }

        using (Open(
            s,
            1))
        {
        }

        lock (Gate(
            1,
            2))
        {
        }

        switch (Kind(
            s,
            1))
        {
            case 1:
            {
                break;
            }
        }

        while (Pending(
            s,
            1))
        {
        }

        var x
            = name
            ?? throw new ArgumentNullException(
                nameof(name));

        yield return Make(
            1,
            2);
    }
}
