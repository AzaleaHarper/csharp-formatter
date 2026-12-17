public class Pairs
{
    public void Arguments(
        int i,
        int n,
        int a,
        int b,
        int count,
        int x,
        bool c,
        string name,
        object o)
    {
        Use(
            i < n,
            a + b);

        Use(
            count == 1,
            x & Mask);

        Use(
            a && b,
            o.Ok || c);

        Use(
            name ?? "none",
            o is int or long);
    }

    public string Arms(
        int i,
        int n,
        int a,
        int b,
        int count,
        int x,
        bool c,
        string name,
        object o)
    {
        return o switch
        {
            1 => i < n,
            2 => a + b,
            3 => count == 1,
            4 => x & Mask,
            5 => a && b,
            6 => o.Ok || c,
            7 => name ?? "none",
            int or long => "n",
            int i when i > 0 => "p",
            int i when a && b => "q",
            _ => "d",
        };
    }

    public int Bits(
        int x)
        => x & Mask;

    public bool Both(
        bool a,
        bool b)
        => a && b;

    public bool Chains(
        int a,
        int b,
        int c,
        int d,
        string name,
        object o)
    {
        var three
            = a
            + b
            + c;

        var pairLeft
            = a + b
            > 0;

        var pairRight
            = a
            + b * c;

        var parens
            = (a * b)
            * (c * d);

        var logical
            = a
            && b
            && c;

        var mixed
            = a
            && b > 0;

        var coalesce
            = a
            ?? b
            ?? c;

        var fallback
            = name
            ?? Fallback(
                1);

        var pattern
            = o is int
            or long
            or short;

        var call
            = Make(
                1,
                2)
            + a;

        var calls
            = Make(
                1)
            + Make(
                2);

        var length
            = settings
                .Printer
                .Name
                .Length
            > 10;

        var ternary
            = a
            + (ok
                ? 1
                : 2);

        var list
            = o.Tags
            == [
                1,
                2,
            ];

        if (a + b
            > 0)
        {
            return a
                && b
                && c;
        }

        if (o is int
            or long
            or short)
        {
            return name
                ?? Fallback(
                    1);
        }

        Use(
            a
                && b
                && c,
            (a * b)
                * (c * d));

        people
            .Where(
                p => p.Ok
                    && p.Paid
                    && p.Age >= 18);

        return o switch
        {
            1 => a
                + b
                + c,
            int
                or long
                or short => "n",
            int i
                when i > 0
                    && i < 10
                => "small",
            _ => a
                ?? b
                ?? c,
        };
    }

    public bool Declaration(
        int i,
        int n,
        int a,
        int b,
        int count,
        int x,
        bool c,
        string name,
        object o)
    {
        var less
            = i < n;

        var sum
            = a + b;

        var one
            = count == 1;

        var bits
            = x & Mask;

        var both
            = a && b;

        var either
            = o.Ok || c;

        var label
            = name ?? "none";

        var kind
            = o is int or long;

        return less;
    }

    public bool Either(
        Order o,
        bool c)
        => o.Ok || c;

    public bool Kind(
        object o)
        => o is int or long;

    public void Labels(
        object o,
        int i,
        bool a,
        bool b)
    {
        switch (o)
        {
            case int or long:
            {
                break;
            }
            case 2 or 3:
            {
                break;
            }
            case int i when i > 0:
            {
                break;
            }
            case int i when a && b:
            {
                break;
            }
        }
    }

    public void Lambdas(
        List<Person> people,
        int n,
        int b,
        int c)
    {
        people
            .Where(
                p => p.Age >= 18);

        people
            .Select(
                p => p.Age + b);

        people
            .Where(
                p => p.Count == 1);

        people
            .Select(
                p => p.Flags & Mask);

        people
            .Where(
                p => p.Ok && c);

        people
            .Where(
                p => p.Ok || c);

        people
            .Select(
                p => p.Name ?? "none");

        people
            .Where(
                p => p is Child or Teen);
    }

    public bool Less(
        int i,
        int n)
        => i < n;

    public string Name(
        string name)
        => name ?? "none";

    public bool One(
        int count)
        => count == 1;

    public bool Return(
        int i,
        int n,
        int a,
        int b,
        int count,
        int x,
        bool c,
        string name,
        object o)
    {
        if (i < n)
        {
            return a + b;
        }

        if (count == 1)
        {
            return x & Mask;
        }

        if (a && b)
        {
            return o.Ok || c;
        }

        if (o.Ok || c)
        {
            return name ?? "none";
        }

        if (name ?? "none")
        {
            return o is int or long;
        }

        if (o is int or long)
        {
            return count == 1;
        }

        return i < n;
    }

    public bool Statement(
        int i,
        int n,
        int a,
        int b,
        int count,
        int x,
        bool c,
        string name,
        object o)
    {
        _less
            = i < n;

        _sum
            = a + b;

        _one
            = count == 1;

        _bits
            = x & Mask;

        _both
            = a && b;

        _either
            = o.Ok || c;

        _name
            = name ?? "none";

        _kind
            = o is int or long;

        return _less;
    }

    public int Sum(
        int a,
        int b)
        => a + b;
}
