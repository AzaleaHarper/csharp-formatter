namespace Library;

public class Shelf
{
    public static /* shared */ /* by all */ int Made;

    public /* seen */ static int Sold;

    private readonly List<int> _rows
        = new /* empty at first */ List<int>();

    private readonly List<int> _taken
        = new();

    public string Label(
        object book,
        int row)
    {
        var text
            = "row " /* the number */
            + row;

        var plain
            = $"row {row}";

        if (book /* maybe none */
            == null)
        {
            return plain;
        }

        switch (row) // by height
        {
            case 1:
            {
                return text;
            }
            default:
            {
                return this /* shelf */.ToString();
            }
        }
    }
}
