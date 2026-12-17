public class Physics
{
    public int Four
        => a
        + b
        + c;

    public int Call()
    {
        return Weigh(
            2,
            1)
            + Make(
                3,
                4)
            + 1;
    }

    public void Default(
        E two
            = E.R
            | E.W
            | E.X) { }

    public double Energy(
        double mass,
        double velocity,
        double height,
        double gravity)
    {
        var potential
            = mass
            * gravity
            * height;

        var d
            = Weigh(
                2,
                1)
            ?? 1;

        var ok
            = Make(
                1)
            + Make(
                2)
            > 0
            && o.Ok;

        var first
            = mass
            * gravity
            * height
            * velocity
            > 1
            && velocity > 2;

        var later
            = velocity > 2
            && mass
                * gravity
                * height
                > 1;

        var withCall
            = a
            + Make(
                3,
                4)
            + b;

        Order e
            = new()
            {
                Total
                    = a
                    + b
                    + c,
                Flag = ok,
            };

        _x
            = Make(
                1,
                2)
            + Make(
                3,
                4)
            > 0
            && o.Ok;

        Use(
            a
                + b
                + c);

        Func<Order, int> f
            = o => o
                .Check(
                    1)
                + o
                    .Check(
                        2)
                + 1;

        return kinetic
            + potential
            + mass
                * gravity
                * height
                * velocity
                * velocity
                * 0.5
            + 1;
    }

    public bool First()
    {
        return mass
            * gravity
            * height
            * velocity
            > 1
            && velocity > 2;
    }

    public void Header(
        object o)
    {
        if (o is Order
            {
                Id: 1,
                Name: "x",
            } order
            && order.Ok)
        {
        }

        if (a
            && b
            && c)
        {
        }

        if (o is int
            or long
            or short)
        {
        }

        var kind
            = o is int
            or long
            or short;
    }

    public bool Later()
    {
        return velocity > 2
            && mass
                * gravity
                * height
                > 1;
    }

    public enum E
    {
        R = 1,
        W = 2,
        X = 4,
        RWX
            = R
            | W
            | X,
    }
}
