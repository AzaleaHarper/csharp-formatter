namespace Library;

public class Shelf
{
    static /* shared */ public /* by all */ int Made;

    public /* seen */ static int Sold;

    private readonly List<int> _rows = new /* empty at first */ List<int>();

    private readonly List<int> _taken = new List<int>();

    public string Label(object book, int row)
    {
        string text = "row " /* the number */ + row;
        string plain = "row " + row;

        if (book /* maybe none */ == null)
        {
            return plain;
        }

        switch (row) // by height
        {
            case 1:
                return text;
            default:
                return this /* shelf */ .ToString();
        }
    }
}
