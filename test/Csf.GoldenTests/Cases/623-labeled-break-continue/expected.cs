using System.Collections.Generic;

namespace Foo;

public class LabeledJumps
{
    public int Count(
        int[][] grid)
    {
        var total
            = 0;

    outer:
        for (
            var row = 0;
            row < grid.Length;
            row++)
        {
            for (
                var column = 0;
                column < grid[row].Length;
                column++)
            {
                if (grid[row][column] < 0)
                {
                    continue outer;
                }

                if (grid[row][column] == 0)
                {
                    break outer;
                }

                total++;
            }
        }

        return total;
    }

    public int Dispatch(
        int code)
    {
        var result
            = 0;

    pick:
        switch (code)
        {
            case 0:
            {
                for (
                    var index = 0;
                    index < 3;
                    index++)
                {
                    if (index == code)
                    {
                        break pick;
                    }

                    result++;
                }

                break;
            }
            default:
            {
                result
                    = -1;

                break;
            }
        }

    retry:
        do
        {
            result++;

            if (result < 0)
            {
                continue retry;
            }
        }
        while (result < 2);

        return result;
    }

    public int Retry()
    {
        var attempts
            = 0;

    again:

        attempts++;

        if (attempts < 3)
        {
            goto again;
        }

        return attempts;
    }

    public int Scan(
        IEnumerable<int> numbers)
    {
        var seen
            = 0;

    each:
        // the loop the label names
        foreach (var number in numbers)
        {
            var step
                = number;

        inner:
            while (step > 0)
            {
                step--;

                if (step == 3)
                {
                    continue each;
                }

                do
                {
                    if (step == 5)
                    {
                        break inner;
                    }

                    step--;
                }
                while (step > 7);
            }

            seen++;
        }

        return seen;
    }
}
