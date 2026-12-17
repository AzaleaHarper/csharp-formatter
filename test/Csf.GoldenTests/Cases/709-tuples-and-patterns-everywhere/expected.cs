public class Shapes
{
    public string Match(
        object o)
    {
        if (o is Order
            {
                Id: 1,
                Name: "x",
            })
        {
        }

        if (o is int
            or long
            or short)
        {
        }

        var ok
            = o is Order
            {
                Id: 1,
                Name: "x",
            };

        Register(
            x => (
                x,
                1));

        foreach (var (a, b) in pairs)
        {
        }

        if (o is (
            1,
            2))
        {
        }

        return o switch
        {
            string
            {
                Length: > 0,
            } s => s,
            [
                1,
                ..,
            ] => "list",
            int
                or long => "number",
            (
                1,
                2) => "tuple",
            _ => "other",
        };
    }

    public (int a, int b) Pair()
        => (
            1,
            2);
}
