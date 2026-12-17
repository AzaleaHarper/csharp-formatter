using System;

internal ref struct Cursor
{
    private readonly ReadOnlySpan<int> items;

    private int index;

    public Cursor(
        ReadOnlySpan<int> items)
    {
        this
            .items
            = items;

        index
            = 0;
    }

    public ref readonly int Current
        => ref items[index];

    public bool MoveNext(
        scoped ReadOnlySpan<int> ignored)
    {
        index++;

        return index < items.Length;
    }
}

internal static class Pick
{
    private static int fallback;

    public static ref readonly int Fallback()
        => ref fallback;

    public static ref int Largest(
        int[] values)
    {
        var best
            = 0;

        for (
            int i = 1;
            i < values.Length;
            i++)
        {
            if (values[i] > values[best])
            {
                best
                    = i;
            }
        }

        return ref values[best];
    }

    public static void Use(
        int[] values)
    {
        ref int largest
            = ref Largest(
                values);

        largest
            = 0;

        ref readonly int f
            = ref Fallback();

        Console
            .WriteLine(
                f);
    }
}
