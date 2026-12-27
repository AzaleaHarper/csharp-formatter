namespace Library;

public class Shelf /* of oak */
    : Furniture /* sold */
{
    private readonly int /* in cm */ _width /* outside */
        = /* default */ 80;

    public int Count(
        int rows /* from the floor */,
        int width)
    {
        foreach /* each one */ (var row /* number */ in /* all */ Rows(rows))
        {
            if /* wide */ (row /* here */
                > width) // too far out
            {
                continue /* with the next */;
            }
        }

        return Sum(
            /* first */ rows,
            width /* last */) /* plus one */
            + _width;
    }

    public int /* never negative */ Free( // of all rows
        int rows)
        => rows /* minus */
        - /* the taken */ 1;

    public int[] Rows(
        int rows)
        =>
        [
            rows, /* only */
        ];

    public int Sum(
        int a,
        int b)
        => a // left
        + b;
}

public class Furniture;
