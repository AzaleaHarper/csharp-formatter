using System.Linq;

namespace Foo;

public class Limits
{
    // A comment before an operator stays on its own line above that operator.
    public bool Any(
        int[] items,
        int limit)
    {
        return limit > 0
            && items
                .Any(
                    item =>
                        Check
                            .IsInside(
                                item,
                                limit)
                        // the upper bound matters too
                        && item
                            .ToString()
                            .Any(character => character is 'x'));
    }

    // A ternary keeps the comments after its condition and its true branch, and the
    // comments above its ? and : lines.
    public string Describe(
        bool flag,
        int item,
        string text)
    {
        return flag // set by the caller
            ? Check
                .Name(
                    item) // the item's own name
            : text;
    }

    public string Explain(
        bool flag,
        string text)
    {
        return flag
            // when the flag is set
            ? text
            // otherwise
            : "none";
    }

    // A same-line comment after a member call that is a chopped operand prints once.
    public bool Inside(
        int item,
        int limit)
    {
        return Check
            .IsInside(
                item,
                limit) // the upper bound matters too
            && item < limit;
    }

    public string Name(
        string first,
        int item)
    {
        return first
            ?? Check
                .Name(
                    item) // falls back to the item's own name
            ?? "none";
    }

    // An argument's comment goes after its comma.
    public int Pick(
        int item,
        int limit)
    {
        return Check
            .Pick(
                Check
                    .Count(
                        item), // the first choice
                limit);
    }

    public int Sum(
        int a,
        int b)
    {
        return a
            // b counts twice
            + b
            + b;
    }

    public int Total(
        int item)
    {
        var total
            = Check
                .Count(
                    item) // every unit, sold or not
                + item;

        return total;
    }
}

public static class Check
{
    public static int Count(
        int item)
        => item;

    public static bool IsInside(
        int a,
        int b)
        => a < b;

    public static string Name(
        int item)
        => item
            .ToString();

    public static int Pick(
        int a,
        int b)
        => a + b;
}
