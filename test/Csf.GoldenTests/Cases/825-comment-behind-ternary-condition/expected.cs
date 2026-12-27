namespace Library;

public class Shelf
{
    public string Label(
        int books,
        int free,
        int rows)
    {
        var state
            = books > free // more taken than free
            ? "full"
            : "open";

        var width
            = books + free
            > rows * 2 // both sides count
            ? books // the taken ones
            : free; // the rest

        var note
            = books > rows /* one per row */
            ? state
            : "none";

        return books > 0 // an empty shelf has no label
            ? $"{state}{width}"
            : note;
    }
}
