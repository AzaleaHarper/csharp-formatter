// The `{ key, value }` element of a dictionary initializer, and the row of a
// multi-dimensional array, open `{` on the element's own line, their items one level in,
// with no blank line around them and no trailing comma inside (spec § 3, § 8).
using System.Collections.Generic;

namespace Dictionaries;

public class Lookup
{
    private readonly Dictionary<int, string> _names
        = new()
        {
            {
                1,
                "one"
            },
            {
                2,
                "two"
            },
        };

    private readonly int[,] _grid
        = new int[,]
        {
            {
                1,
                2,
            },
            {
                3,
                4,
            },
        };

    public Dictionary<int, string> Build(
        int x)
    {
        Dictionary<int, string> names
            = new()
            {
                {
                    1,
                    "one"
                },
                // the second
                {
                    2,
                    Make(
                        x)
                },
                {
                    3,
                    "three"
                }, // last
            };

        Dictionary<int, string> indexed
            = new()
            {
                [1] = "one",
                [2] = "two",
            };

        return names;
    }

    private static string Make(
        int x)
        => x
            .ToString();
}
