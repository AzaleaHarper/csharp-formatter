// An `into` continuation keeps `into g` on the line of the `group` or `select` that carries
// it and its own clauses carry on at the level of the clauses before it, however many
// continuations follow; a continuation clause's value breaks from its clause's line as it
// would anywhere (spec § 3).
using System.Collections.Generic;
using System.Linq;

public class Queries
{
    public IEnumerable<string> Grouped(
        IEnumerable<Order> orders)
    {
        var names
            = from o in orders
                group o by o.Kind into g
                where g
                    .Any(
                        x => x.Ok)
                select g
                    .Key
                    .ToString();

        return names;
    }

    public IEnumerable<int> Twice(
        IEnumerable<Order> orders)
    {
        return from o in orders
            select o.Kind into kind
            where kind > 0
            select kind * 2 into doubled
            orderby doubled
            select doubled;
    }
}

public class Order
{
    public int Kind { get; set; }

    public bool Ok { get; set; }
}
