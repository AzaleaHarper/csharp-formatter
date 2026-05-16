public class SemanticKitchenSink
{
    public int Value { get; set; }
    public int Add(
        int a,
        int b)
    {
        return a + b;
    }

    public bool HasName(
        string name)
    {
        return name is not null;
    }

    public bool IsEmpty(
        string text)
    {
        return text is null;
    }
}
