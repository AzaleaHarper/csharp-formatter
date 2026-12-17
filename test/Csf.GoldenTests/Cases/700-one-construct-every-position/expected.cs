using System;
using System.Collections.Generic;

public class Positions
{
    private readonly int _field
        = Make(
            1,
            2);

    public int Property { get; set; }
        = Make(
            1,
            2);

    public int Body
        => Make(
            1,
            2);

    public Func<int, int> Lambda
        = x => Make(
            x,
            2);

    public IEnumerable<int> Every(
        int a,
        object o)
    {
        Make(
            1,
            2);

        var value
            = Make(
                1,
                2);

        var sum
            = Make(
                1,
                2)
            + a;

        Use(
            Make(
                1,
                2));

        if (Make(
            1,
            2))
        {
        }

        while (Make(
            1,
            2))
        {
        }

        do
        {
        }
        while (Make(
            1,
            2));

        foreach (var item in Make(
            1,
            2))
        {
        }

        lock (Make(
            1,
            2))
        {
        }

        using (Make(
            1,
            2))
        {
        }

        switch (Make(
            1,
            2))
        {
            case 1:
            {
                break;
            }
        }

        var label
            = o switch
            {
                1 => Make(
                    1,
                    2),
                int i
                    when Make(
                        i,
                        2)
                    => "when",
                _ => "other",
            };

        switch (o)
        {
            case int i
                when Make(
                    i,
                    2):
            {
                break;
            }
        }

        try
        {
        }
        catch (Exception e)
        when (Make(
            e,
            2))
        {
        }

        var fallback
            = a
            ?? throw Make(
                1,
                2);

        yield return Make(
            1,
            2);

        throw Make(
            1,
            2);
    }

    public int Returns()
        => Make(
            1,
            2);
}
