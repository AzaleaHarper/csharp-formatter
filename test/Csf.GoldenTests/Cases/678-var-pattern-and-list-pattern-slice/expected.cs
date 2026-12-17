internal static class Shapes
{
    public static string Describe(
        int[] values)
        => values switch
        {
            [] => "empty",
            [
                var only,
            ] => $"one: {only}",
            [
                var first,
                ..var rest,
            ]
                when rest.Length > 3
                => $"{first} then {rest.Length} more",
            [
                _,
                ..var middle,
                var last,
            ] => $"ends at {last} with {middle.Length} between",
            _ => "other",
        };

    public static int Score(
        object item)
    {
        if (item is var anything && anything is int n)
        {
            return n;
        }

        switch (item)
        {
            case var x when x is null:
            {
                return -1;
            }
            case string
                {
                    Length: var length,
                }:
            {
                return length;
            }
        }

        return item is int[]
            and [
                ..var all,
            ]
            ? all.Length
            : 0;
    }
}
