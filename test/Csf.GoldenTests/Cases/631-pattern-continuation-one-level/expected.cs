namespace N;

public class Node
{
    public bool IsStatic { get; set; }

    public int Kind { get; set; }

    public Node Parent { get; set; }
}

public class C
{
    public bool A(
        int x)
        => x is 1
            or 2
            or 3;

    public bool B(
        object value)
    {
        return value is int
            or long;
    }

    public int Compute(
        int a,
        int b,
        bool c,
        string d)
        => a;

    public void D(
        bool flag,
        Node node,
        int x)
    {
        var matched
            = x is > 0
                and < 100;

        Use(
            matched);

        if (x is 1
            or 2)
        {
            Use(
                flag);
        }

        if (flag
            && x is 1
                or 2)
        {
            Use(
                flag);
        }

        while (x is > 0
            and < 10)
        {
            x--;
        }

        var label
            = x switch
            {
                1
                    or 2 => "low",
                _ => "other",
            };

        Use(
            label);

        var tight
            = x is 1
                or > 5
                    and < 10;

        Use(
            tight);

        Use(
            x is 1
                or 2);

        var picked
            = x is 1
                or 2
                ? "a"
                : "b";

        Use(
            picked);

        if (x is not (1
            or 2))
        {
            Use(
                flag);
        }

        var wrapped
            = x switch
            {
                1
                    or 2 => Compute(
                        x,
                        node
                            .Kind,
                        flag,
                        "a long argument to make it wrap"),
                _ => 0,
            };

        Use(
            wrapped);

        var kind
            = node
                .Kind is 1
                    or 2;

        Use(
            kind);

        if (node
                .Kind is 1
                    or 2)
        {
            Use(
                kind);
        }

        while (node
                .Parent
                .Kind is 1
                    or 2)
        {
            node
                = node
                    .Parent;
        }
    }

    public bool P(
        Node method)
        => method
            .Kind is 1
                or 2
                or 3
            || method
                .IsStatic
            || method
                .Parent is null;

    public bool Q(
        Node node)
    {
        return node
            .Parent
            .Kind is 1
                or 2
            && node
                .IsStatic;
    }

    public void Use(
        object o) { }
}
