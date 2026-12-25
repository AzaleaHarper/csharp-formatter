using System;
using System.Collections.Generic;
using System.IO;

namespace Library;

public class Shelf // the shelves of one wall
{ // every member is a row
    private readonly List<string> _titles
        = new();

    public int Count(
        int count)
    {
        try
        {
            count
                += _titles.Count;
        } // counted
        catch (IOException)
        {
            count
                = 0;
        } // nothing to count
        finally
        {
            count++;
        }

        do
        {
            count--;
        } // one row fewer
        while (count > 3);

        return count;
    }
} // Shelf

public class Catalogue<TBook> // one catalogue per house
{
}

public class Index /* empty for now */ { }

public record Row(
    int Number); // a row of a shelf

public struct Place // where a book stands
{
    public int Row;
} // Place

public interface IReader // anyone who reads
{ // nothing to do yet
} // IReader

public enum Wall // the four walls
{ // clockwise
    North,
    East,
} // Wall

public class Ledger
    : IDisposable // closes its file
{
    public void Dispose() { }
}

public class Loan<TBook>
    where TBook : class // one loan
{
}

public record Copy(
    int Number) // one copy of a book
{
    public int Year;
}
