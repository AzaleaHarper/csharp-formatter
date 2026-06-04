public class C
{
    public void M(Row row, Result result)
    {
        Print($"{row.Cell.Value, -10} " + $"{row.Items[0].Name, 7}");
        Print($"pass rate {row.Rate:P1}; " + $"first failure: {(result.Failed.Count > 0 ? result.Failed[0].Reason : "none")}");
    }

    private static void Print(string s)
    {
    }
}
