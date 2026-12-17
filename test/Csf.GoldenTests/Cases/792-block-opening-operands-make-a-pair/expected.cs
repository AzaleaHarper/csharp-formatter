// An operand that opens a block, nothing of it breaking before the block, counts as an atom
// for the pair rule (spec § 3): the pair's line holds the header and the block opens below
// it at that line's indent, in a condition, after `=`, after `return` and as an argument. A
// creation with arguments, or a pair that is itself an operand, breaks the chain as any
// operand with parts does.
using System;

namespace Blocks;

public class Compare
{
    public bool Returned(
        Order o)
    {
        return o == new Order
        {
            Id = 1,
        };
    }

    public void Run(
        Order o,
        Order template,
        int a,
        bool ok)
    {
        if (o == new Order
            {
                Id = 1,
            })
        {
        }

        while (o != new Order
            {
                Id = 2,
            })
        {
        }

        x
            = a + new Order
            {
                Id = 1,
            };

        var same
            = o == new Order
            {
                Id = 1,
            };

        var tagged
            = o.Tags ==
            [
                1,
                2,
            ];

        var shaped
            = o == new
            {
                Id = 1,
            };

        var copied
            = o == template with
            {
                Id = 3,
            };

        var picked
            = a ?? o.Kind switch
            {
                1 => 2,
                _ => 3,
            };

        var created
            = o
            == new Order(
                1,
                2)
            {
                Id = 1,
            };

        var both
            = o == new Order
            {
                Id = 1,
            }
            && ok;

        Use(
            o == new Order
            {
                Id = 1,
            });
    }

    private static void Use(
        object value) { }

    public bool Same(
        Order o)
        => o == new Order
        {
            Id = 1,
        };
}
