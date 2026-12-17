public class TypeTests
{
    public object Atoms(
        object o,
        Settings settings)
    {
        var a
            = o is Order;

        var b
            = o as Order;

        var c
            = o is Order order;

        var d
            = o is not null;

        var e
            = settings.Printer is Order;

        var f
            = o as Order ?? fallback;

        if (o is Order)
        {
            return o as Order;
        }

        Use(
            o is Order,
            o as Order);

        return o is Order
            ? 1
            : 2;
    }

    public bool ListPattern(
        int[] value)
        => value is int[]
        [
            1,
            2,
            ..
        ];

    public object Members(
        Settings settings)
    {
        return new Order
        {
            Flag = settings.Printer is Order,
            Owner
                = Make(
                    1,
                    2) as Order,
        };
    }

    public object Parts(
        object o,
        Settings settings)
    {
        var g
            = Weigh(
                2,
                1) as object;

        var h
            = Make(
                1,
                2) is Order;

        var i
            = settings
                .Printer
                .Name is string;

        var j
            = Weigh(
                2,
                1) as object
            ?? fallback;

        var k
            = a + b is int;

        if (Make(
            1,
            2) is Order)
        {
            return Weigh(
                2,
                1) as object;
        }

        Use(
            Make(
                1,
                2) is Order,
            Weigh(
                2,
                1) as object);

        people
            .Select(
                p => p
                    .Owner
                    .Name as string);

        return o switch
        {
            1 => Make(
                1,
                2) as Order,
            _ => settings
                .Printer
                .Name is string,
        };
    }
}
