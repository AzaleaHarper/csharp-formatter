// Below C# 12 a collection expression does not compile, so the array initializer keeps its
// braces: `=` on the continuation line, `{` on the line after it (spec § 12).
namespace Arrays;

public class Primes
{
    public int[] None
        = { };

    public int[] Single
        =
        {
            2,
        };

    public int[] Small
        =
        {
            2,
            3,
            5,
        };

    public string[] Names { get; }
        =
        {
            "two",
            "three",
        };

    public int[] First()
    {
        int[] first
            =
            {
                2,
            };

        return first;
    }
}
