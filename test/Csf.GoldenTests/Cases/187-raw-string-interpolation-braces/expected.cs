public class C
{
    public string Render(
        string input)
    {
        var output
            = $$"""value = {{input}}""";

        return output;
    }
}
