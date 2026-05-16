public class SemanticKitchenSink
{
    public int Value { get; set; }
    public int Add(
        int a,
        int b)
    {
        return a + b;
    }

    public int Echo(
        int x)
    {
        return x;
    }

    public string Greet(
        string name)
    {
        return $"hi {name}";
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
