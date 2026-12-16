using System;

internal class Buffers
{
    public int Sum(
        int count)
    {
        Span<int> values
            = stackalloc int[count];

        ReadOnlySpan<byte> bytes
            = stackalloc byte[]
            {
                1,
                2,
                3,
            };

        for (
            int i = 0;
            i < values.Length;
            i++)
        {
            values[i]
                = i * 2;
        }

        var chars
            = count < 128
                ? stackalloc char[count]
                : new char[count];

        var total
            = 0;

        foreach (var v in values)
        {
            total
                += v;
        }

        var head
            = values
                .Slice(
                    0,
                    2);

        var tail
            = values[2..];

        return total
            + bytes
                .Length
            + chars
                .Length
            + head
                .Length
            + tail
                .Length;
    }
}
