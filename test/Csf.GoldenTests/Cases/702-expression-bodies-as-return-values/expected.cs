using System;
using System.Linq;

public class Bodies
{
    public int this[
        int index]
        => Lines
            .ElementAt(
                index);

    public int Count
        => Lines.Count;

    public string Label
        => ok
            ? "yes"
            : "no";

    public int Sum
    {
        get
            => Add(
                1,
                2);
    }

    public int Total
        => Abs(
            Lines
                .Where(
                    l => l > 0)
                .Sum());

    public int Two
        => Add(
            1,
            2);

    public void Print()
        => Console
            .WriteLine(
                Total);

    public int Twice(
        int x)
        => Add(
            x,
            x);
}
