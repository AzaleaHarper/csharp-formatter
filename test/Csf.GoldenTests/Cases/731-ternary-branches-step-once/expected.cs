public class Labels
{
    public string Prop
        => _maybe is null
        || _count == 0
        ? "a"
        : "b";

    public string Label()
        => ok
        ? "yes"
        : "no";

    public string Links()
    {
        return ok
            ? settings
                .Printer
                .Owner
                .Name
            : settings
                .Printer
                .Model
                .Name
                + "x"
                + "y";
    }

    public string Pick(
        int n,
        bool ok)
    {
        var label
            = ok
            ? "yes"
            : "no";

        var size
            = n == 0
            ? "none"
            : n < 10
                ? "small"
                : "large";

        var made
            = ok
            ? Make(
                1,
                2)
            : Make(
                3,
                4);

        var chain
            = ok
            ? a
                + b
                + c
            : d
                ?? e
                ?? f;

        var cond
            = a
            && b
            && c
            ? x
            : y;

        Order e
            = new()
            {
                Flag
                    = ok
                    ? 1
                    : 2,
            };

        Use(
            ok
                ? 1
                : 2);

        var arm
            = n switch
            {
                1 => ok
                    ? a
                    : b,
                _ => d,
            };

        if (flag
            ? a
            : b)
        {
        }

        return settings
            .Printer
            .Name
            .Length
            > 10
            ? settings
                .Printer
                .Owner
                .Name
            : settings
                .Printer
                .Model
                .Name
                + "x";
    }
}
