using System;
using System.Collections.Generic;
using System.IO;

namespace Library;

public class Shelf
{
    private readonly object _gate
        = new();

    private int _rows;

    public int Rows
    {
        get // the rows counted last
        {
            return _rows;
        }
        set // counted again on the next sort
        {
            _rows
                = value;
        }
    }

    public List<string> Titles { get; }
        = new();

    public int Count(
        int count,
        bool ready)
    {
        // The comment keeps its line when the body gets its braces.
        if (ready) // one more
        {
            count++;
        }
        else // one fewer
        {
            count--;
        }

        // A block comment stays on the header's line as well.
        if (count > 3) /* a full row */
        {
            count
                = 3;
        }

        // The brace was on the header's line: the comment after it stays after it.
        while (count > 0)
        { // counting down
            count--;
        }

        checked // overflow throws
        {
            count
                += count;
        }

        using (var first = Open()) // the catalogue
        using (var second = Open()) // the index
        {
            first.Peek();

            second.Peek();
        }

        return count;
    }

    public void Load()
    {
        try // the catalogue may be missing
        {
            Open();
        }
        catch (IOException) // no catalogue yet
        {
            Reset();
        }
        catch (Exception error) // anything else
        when (error
            .Message
            .Length
            > 0) // that says why
        {
            Report(error);
        }
        finally // always
        {
            Close();
        }
    }

    public int Shelve(
        int count)
    {
        // A comment on a line of its own between two parts of a header stays there.
        using (var first = Open())
        // the second needs the first
        using (var second = Open())
        {
            first.Peek();

            second.Peek();
        }

        try
        {
            Load();
        }
        catch (IOException error)
        // only while the shelf is open
        when (count > 3)
        {
            Report(error);
        }

        switch (count)
        // every row counts
        {
            case 0:
            {
                Reset();

                break;
            }
            default:
            {
                Close();

                break;
            }
        }

        // A lambda's block follows the rule of the statements.
        Action<string> read
            = title => // one title at a time
            {
                Read(title);
            };

        Func<int, int, int> add
            = (left,
               right) => // both rows
            {
                return left + right;
            };

        read("first");

        return add(
            count,
            count);
    }

    private static void Report(
        Exception error) { }

    private static void Close() { }

    public int Sort(
        int count,
        bool ready)
    {
        if (ready) // only a full shelf is sorted
        {
            count++;
        }
        else if (count > 3) // more than one row
        {
            count--;
        }
        else // an empty shelf
        {
            count
                = 0;
        }

        for (var index = 0;
             index < count;
             index++) // one pass per book
        {
            Swap(index);
        }

        foreach (var title in Titles) // in shelf order
        {
            Read(title);
        }

        while (count > 0) // until the shelf is empty
        {
            count--;
        }

        do // at least once
        {
            count++;
        }
        while (count < 3);

        lock (_gate) // one reader at a time
        {
            count++;
        }

        using (var reader = Open()) // closed at the brace
        {
            reader.Peek();
        }

        switch (count) // by size
        {
            case 0:
            {
                Reset();

                break;
            }
            default:
            {
                Swap(count);

                break;
            }
        }

        return count;
    }

    private static void Swap(
        int index) { }

    private static void Read(
        string title) { }

    private static StringReader Open()
    {
        return new StringReader("");
    }

    private static void Reset() { }
}
