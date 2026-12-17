// From C# 12 the array initializer of a field, property or local becomes a collection
// expression and lays out as one; a multi-dimensional array keeps its braces, as does a
// nested collection initializer, which is not an array (spec § 12).
namespace Arrays;

public class Primes
{
    public int[] Small
        =
        [
            2,
            3,
            5,
        ];

    public int[] Single
        =
        [
            2,
        ];

    public int[] None
        = [];

    public string[] Names { get; }
        =
        [
            "two",
            "three",
        ];

    public int[,] Grid
        =
        {
            {
                1,
                2,
            },
            {
                3,
                4,
            },
        };

    public int[][] Jagged
        =
        [
            new[]
            {
                1,
            },
            new[]
            {
                2,
                3,
            },
        ];

    public int[] Commented
        =
        [
            // the first prime
            2, // even
            3,
        ];

    public int[] First()
    {
        int[] first
            =
            [
                2,
            ];

        int[] second
            =
            [
                3,
                5,
            ];

        Holder holder
            = new()
            {
                Items
                    =
                    {
                        2,
                        3,
                    },
            };

        return first;
    }
}
