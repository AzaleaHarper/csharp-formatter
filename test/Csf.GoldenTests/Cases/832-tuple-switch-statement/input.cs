namespace Library;

public class Shelf
{
    public string Place(int row, int column)
    {
        switch (row, column) // both count
        {
            case (0, 0):
                return "corner";
            case (0, _):
                return "bottom";
        }

        switch ((row, column))
        {
            case (1, 1): return "middle";
            default: return "elsewhere";
        }
    }
}
