// A single call with an empty argument list on a name, `this`, `base`, a type or an
// argument-free call is an atom (spec § 3): it stays whole in every position. Two links
// (`o.Items.Clear()`, `Guid.NewGuid().ToString()`), an argument (`o.Reset(1)`) or a
// receiver with parts (`Make(1).Reset()`) make a chain that breaks (spec § 4).
using System;
using System.Collections.Generic;
using System.Linq;

namespace Calls;

public class Animal
{
    public string Name
        = "";

    public virtual string Sound()
        => "";
}

public class Dog
    : Animal
{
    public string Describe()
        => Name + base.Sound();

    public override string Sound()
        => "woof";
}

public class Gate
{
    private readonly List<int> _items
        = new();

    private readonly int[][] _grid
        = [];

    public List<int> Items
        => _items;

    public IEnumerable<int> Counted(
        IEnumerable<Order> orders)
    {
        return from o in orders
            group o by o.Kind into g
            select g.Count();
    }

    public string Label(
        Order o)
    {
        return o.Kind switch
        {
            1 when o.Reset() => o.Name,
            _ => o.Describe(),
        };
    }

    public void Record(
        Order o,
        Order? maybe)
    {
        var cleared
            = o.Reset();

        _items.Clear();

        o
            .Items
            .Clear();

        maybe?.Reset();

        var text
            = Guid.NewGuid()
                .ToString();

        var built
            = Make().Reset();

        var chained
            = Make(
                1)
                .Reset();

        var withArgument
            = o
                .Reset(
                    1);

        var indexed
            = _grid[0].Length;

        Outer outer
            = new()
            {
                Name = o.Name,
                Stamp = o.Reset(),
                Count = Make().Count(),
            };

        Use(
            o.Reset());

        if (o.Reset())
        {
        }

        for (
            var i = Start();
            i < o.Count();
            i++)
        {
        }
    }

    private static Order Make()
        => new Order();

    private static Order Make(
        int id)
        => new Order();

    private static void Use(
        bool flag) { }

    private static int Start()
        => 0;

    public List<int> Sorted(
        List<int> values)
        => values
            .Where(
                x => x
                    .ToString()
                    .Length
                    > 1)
            .ToList();
}
