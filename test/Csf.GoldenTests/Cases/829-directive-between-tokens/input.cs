namespace Library;

public class Shelf
{
    public int Rows
#pragma warning disable CS0618 // the old counter
    {
        get;
        set;
    }
#pragma warning restore CS0618

    public string Kind(int rows)
    {
        return rows switch
#region heights
        {
            1 => "low",
            _ => "high",
        };
#endregion
    }
}
