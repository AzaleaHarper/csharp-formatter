// A query csf cannot rewrite into method calls (a `let`, a second `from`, a `join`, a
// `group … by`, an `into`) keeps query syntax and lays out by spec § 3: `from` on the line
// the query starts on, every later clause on a line of its own one level in, an `into`
// continuation's clauses one level in from the `group`/`select` line that carries it, and a
// clause's value breaking from the clause's line as it would anywhere. The same in every
// position: a declaration, an assignment statement, `return`, an argument, a lambda body, an
// expression body. A comment after a clause stays on its line and a comment on a line of its
// own between clauses keeps its line at the clauses' level; only a comment inside a clause
// but outside its values keeps the query's text (exception 7).
using System.Collections.Generic;
using System.Linq;

public class Queries
{
    public IEnumerable<Order> Argument(
        IEnumerable<Order> orders,
        IEnumerable<Line> lines)
    {
        return Materialize(
            from o in orders
                join l in lines on o.Id equals l.OrderId into ls
                where ls.Any()
                select o);
    }

    private static IEnumerable<Order> Materialize(
        IEnumerable<Order> source)
        => source.ToList();

    public IEnumerable<Order> Callback(
        IEnumerable<Order> orders,
        IEnumerable<Line> lines)
    {
        return Run(
            () => from o in orders
                join l in lines on o.Id equals l.OrderId
                select o);
    }

    private static IEnumerable<Order> Run(
        System.Func<IEnumerable<Order>> query)
        => query();

    public IEnumerable<Order> Commented(
        IEnumerable<Order> orders,
        IEnumerable<Line> lines)
    {
        return from o in orders /* joined below */
            join l in lines on o.Id equals l.OrderId
            select o;
    }

    public IEnumerable<Order> CommentedInsideAClause(
        IEnumerable<Order> orders,
        IEnumerable<Line> lines)
    {
        return from o in orders
        join l in lines /* why */ on o.Id equals l.OrderId
        select o;
    }

    public IEnumerable<Order> CommentedLines(
        IEnumerable<Order> orders,
        IEnumerable<Line> lines)
    {
        return from o in orders // the open ones
            // joined below
            join l in lines on o.Id equals l.OrderId // by id
            select o;
    }

    public IEnumerable<string> Continuations(
        IEnumerable<Order> orders)
    {
        return from o in orders
            select o.Name into name
            where name.Length > 3
            orderby name
            select name;
    }

    public IEnumerable<object> Declaration(
        IEnumerable<Order> orders,
        IEnumerable<Line> lines)
    {
        var joined
            = from o in orders
                join l in lines on o.Id equals l.OrderId
                where o.Ok
                orderby o.Id descending
                select new
                {
                    o,
                    l,
                };

        IEnumerable<object> assigned;

        assigned
            = from o in orders
                let total = o
                    .Lines
                    .Sum(
                        l => l.Amount)
                where total > 0
                select new
                {
                    o.Id,
                    total,
                };

        return joined
            .Concat(
                assigned);
    }

    public IEnumerable<int> Grouped(
        IEnumerable<Order> orders)
    {
        return from o in orders
            group o by o.Kind into g
            select g.Count();
    }

    public IEnumerable<int> TypedRange(
        IEnumerable<object> boxes)
        => from int n in boxes
            let doubled = n * 2
            select doubled;

    public IEnumerable<Order> WhereShapes(
        IEnumerable<Order> orders)
    {
        return from o in orders
            from l in o.Lines
            where o.Ok
                && l.Amount > 1
                && l.IsOpen
            where l.Amount > 1
            orderby o.Id descending,
                l.Sku,
                l.Amount ascending
            select o;
    }
}

public class Order
{
    public int Id { get; set; }

    public int Kind { get; set; }

    public string Name { get; set; }
        = "";

    public List<Line> Lines { get; set; }
        = new();

    public bool Ok { get; set; }
}

public class Line
{
    public int Amount { get; set; }

    public bool IsOpen { get; set; }

    public int OrderId { get; set; }

    public string Sku { get; set; }
        = "";
}
