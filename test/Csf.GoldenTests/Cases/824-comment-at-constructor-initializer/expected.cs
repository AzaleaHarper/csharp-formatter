namespace Library;

public class Shelf
    : Furniture
{
    public Shelf()
        : this(
            3) /* three rows */ { }

    public Shelf(
        int rows)
        // a shelf is as wide as its rows
        : base(rows) { }

    public Shelf(
        string name)
        : base(
            name.Length) // the name's length is the width
    {
    }

    public Shelf(
        int rows,
        int width) // two measures
        : base(
            rows * width) { }
}

public class Furniture
{
    public Furniture(
        int width) { }
}
