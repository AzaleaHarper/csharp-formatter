namespace N;

public class Report
{
    public string Describe(
        Row row)
    {
        var rate
            = $"pass rate {row.Rate:P1}; first failure: {(row.Failed.Count > 0 ? row.Failed[0].Reason : "none")}";

        Print(
            $"{row.Cell.Value,-10} {row.Items.Where(item => item.IsActive).Select(item => item.Name).First()}");

        Print(
            $@"C:\{row.Folder.Name}\{string.Join(@"\", row.Parts.Select(part => part.Trim()))}");

        Print(
            $"[{row.Name}] {row.Error?.Trim()}: {row.Items?.First().Name.ToUpperInvariant()}");

        return $"result is {row
            .First()
            .Second()}!";
    }

    private static void Print(
        string text) { }
}
