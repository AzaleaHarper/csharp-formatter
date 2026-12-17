// An element access is one unit with its receiver (spec § 3): the brackets never leave the
// receiver, atom indexes are text, and an index with parts breaks inside the brackets.
using System.Collections.Generic;

namespace Elements;

public class Grid
{
    private readonly int[] _arr
        = new int[8];

    private readonly int[][] _rows
        = new int[2][];

    public int Read(
        Order o,
        int[,] m,
        int i,
        int j,
        Dictionary<string, int> dict,
        string key)
    {
        var a
            = _arr[0];

        var b
            = o.Items[i];

        var c
            = m[i, j];

        var d
            = _arr[
                Compute(
                    1)];

        var e
            = o
                .Items[i]
                .Id;

        var f
            = _arr[0].ToString();

        var g
            = _rows[i][j];

        var h
            = o?.Items[i];

        var k
            = _arr[
                i + 1];

        var l
            = _arr[^1];

        var n
            = dict[key].ToString();

        var p
            = o
                .Items[
                    Compute(
                        i)]
                .Id;

        var q
            = m[
                Compute(
                    i),
                Compute(
                    j)];

        var r
            = o
                .Items[i]!
                .Id;

        return _arr[
            o
                .Items
                .Count];
    }

    private static int Compute(
        int x)
        => x;
}
