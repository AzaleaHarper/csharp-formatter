public class Choices
{
    public void Pick(
        int count,
        bool ok,
        object a,
        object b,
        object c,
        string name)
    {
        if (count == 1
            ? true
            : false)
        {
        }

        if (a
            ?? c)
        {
        }

        if (a
            ?? b
            ?? c)
        {
        }

        var x
            = name
                ?? "none";

        var y
            = name
                ?? Fallback(
                    1);

        Use(
            ok
                ? 1
                : 2);

        Use(
            a
                && b
                && c);

        Use(
            a
                || b,
            c);

        Use(
            name
                ?? "none");

        while (ok
            ? a
            : b)
        {
        }

        var size
            = count == 0
                ? "none"
                : count < 10
                    ? "small"
                    : "large";
    }
}
