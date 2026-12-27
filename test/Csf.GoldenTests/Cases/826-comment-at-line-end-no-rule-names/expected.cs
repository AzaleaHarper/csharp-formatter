namespace Library;

public class Shelf<T> // one kind of thing
    where T : class // no numbers
    , new()
{
    public int Rows // counted from the floor
    { get; set; }

    public string Kind(
        int rows)
    {
        var kind
            = rows switch // by height
            {
                1 => "low",
                _ => "high",
            };

        var shape
            = new // for the label
            {
                Kind = kind,
                Rows = rows,
            };

    again: // the lift comes back here
        while (rows > 3)
        {
            rows--;

            goto again;
        }

        return // the label's text
            shape.ToString() ?? kind;
    }
}
