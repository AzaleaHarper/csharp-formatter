// Every list the grammar allows a trailing comma in takes one after its last element, a list
// of one element included: initializers, collection expressions, anonymous objects, property
// and list patterns, enum members and switch arms (spec § 12). The dictionary element
// `{ key, value }` takes none (CS1525).
using System.Collections.Generic;

namespace Commas;

public enum Kind
{
    Single,
}

public class Catalogue
{
    private readonly int[] _one
        =
        [
            1,
        ];

    private readonly List<int> _list
        = new()
        {
            1,
        };

    private readonly int[] _array
        = new[]
        {
            1,
        };

    public string Describe(
        Order o)
    {
        Order order
            = new()
            {
                Id = 1,
            };

        var shape
            = new
            {
                o.Id,
            };

        var copy
            = order with
            {
                Id = 2,
            };

        Dictionary<int, string> map
            = new()
            {
                {
                    1,
                    "a"
                },
            };

        var pattern
            = o is
            {
                Id: 1,
            };

        var typed
            = o is Order
            {
                Id: 1,
                Name: "x",
            } named
            && named.Ok;

        var list
            = o.Tags is
            [
                1,
            ];

        var slice
            = o.Tags is
            [
                1,
                ..,
            ];

        return o.Id switch
        {
            _ => "any",
        };
    }
}
