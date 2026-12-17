// An initializer or anonymous-object member whose value is an atom stays on one line; a value
// with parts splits at `=` as a declaration does; a collection value keeps `Name =` on the
// member's line and opens `[` below it (spec § 3).
using System;

namespace Members;

public class Builder
{
    public Order Build(
        Owner owner,
        int x,
        Order template)
    {
        Order order
            = new()
            {
                Id = 1,
                Name
                    = Make(
                        x),
                Owner = owner.Name,
                Stamp = Guid.NewGuid(),
                Label = $"order-{x}",
                Tags
                    =
                    [
                        1,
                        2,
                    ],
                Items
                    =
                    {
                        1,
                        2,
                    },
                Child
                    = new Order
                    {
                        Id = 2,
                    },
                Total
                    = x + 1,
                Count
                    = owner
                        .Items
                        .Count,
            };

        var shape
            = new
            {
                Id = 1,
                Name
                    = Make(
                        x),
                owner.Name,
                Tags
                    = new[]
                    {
                        1,
                    },
                Total
                    = x + 1,
            };

        var copy
            = template with
            {
                Id = 3,
                Name
                    = Make(
                        x),
                Owner = owner.Name,
            };

        return order;
    }

    private static string Make(
        int x)
        => x.ToString();
}
