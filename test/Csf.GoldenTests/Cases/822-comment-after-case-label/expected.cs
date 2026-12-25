namespace Library;

public class Shelf
{
    public int Sort(
        int count,
        object book)
    {
        switch (count)
        { // the rows of the shelf
            case 0: // nothing to sort
            {
                Reset();

                break;
            }
            case 1: // a single book
            case 2: // a pair
            {
                Swap(count);

                break;
            }
            default: // three or more
            {
                Swap(0);

                Swap(count);

                break;
            }
        }

        switch (book)
        {
            case string title when title.Length > 3: // a long title
            {
                Read(title);

                break;
            }
            case int row: /* a row number */
            {
                Swap(row);

                break;
            } // the row is sorted
            case null: // an empty place
            {
                Reset();

                break;
            }
            // nothing else stands on a shelf
        }

        return count;
    }

    private static void Reset() { }

    private static void Swap(
        int index) { }

    private static void Read(
        string title) { }
}
