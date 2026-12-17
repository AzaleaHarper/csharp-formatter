// A single member access with no argument list is an atom (spec § 3): it stays whole in
// every position and on any receiver; two links, or one link with an argument list, break.
using System.Collections.Generic;
using System.Linq;

namespace Gates;

public class Gate
{
    private int _x;

    public int Age(
        Visitor visitor)
    {
        return visitor.Age;
    }

    public bool Both(
        Visitor visitor)
        => visitor.HasTicket
            && visitor.Age >= 18;

    public bool Closed(
        Order o)
        => !o.Ok;

    public string Label(
        Order o)
    {
        return o.Kind switch
        {
            1 => o.Name,
            2 when o.Ok => o.Label,
            _ => o
                .Owner
                .Name,
        };
    }

    public void Loop(
        List<Order> orders)
    {
        foreach (var order in orders
            .Where(
                x => x.Ok))
        {
            Use(
                order.Ok);
        }
    }

    public List<string> Names(
        List<Person> people)
    {
        return people
            .Where(
                p => p.IsActive)
            .Select(
                p => p.Name)
            .ToList();
    }

    public void Record(
        Visitor visitor,
        Order o)
    {
        var ticket
            = visitor.HasTicket;

        Use(
            visitor.HasTicket);

        _x
            = (int)o.Id;

        var ok
            = o?.Ok;

        var owner
            = o
                .Owner
                .Name;

        var count
            = visitor
                .Tickets
                .Count;

        var made
            = Make(
                1).Id;

        var cleared
            = o
                .Reset();

        Outer outer
            = new()
            {
                Name = o.Name,
                Stamp
                    = o
                        .Reset(),
            };
    }

    private void Use(
        bool flag) { }

    private Order Make(
        int id)
        => new Order();
}
