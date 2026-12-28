/// <summary>A basket of fruit.</summary>

/// <remarks>One to a table.</remarks>
public class Basket
{
    /// <summary>How many fit.</summary>

    /// <remarks>Never less than one.</remarks>
    public int Size;

    /// <summary>Adds a fruit.</summary>

    /// <param name="fruit">The fruit.</param>

    /// <returns>How many it holds.</returns>
    [Pure]
    /// first

    /// second
    public int Add(
        /// what

        /// goes in
        string fruit)
    {
        /// third

        /// fourth
        return Count(fruit);
    }

    // The control: a line comment keeps no blank line below it.
    // Two of them.
    private int Count(
        string fruit)
        => fruit.Length;

    // Between two tokens the layout has no place for a comment.
    private
        /// fifth

        /// sixth
        int Most()
        => 9;
}
