public class Headers
{
    public void Rows(Order order, string accept)
    {
        var headers = new Dictionary<string, string> { { "Accept", accept }, { "X-Id", order.Id }, { nameof(Order), $"{order.Id}" } };
        var edges = new Dictionary<string, string> { { "kkkkkkkkkkkkkkkkkkkkkkkkkkkkkkkkkkkkkkkkkkkkkkkkkkkkkk", v }, { "qqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqq", v } };
        var parts = new Dictionary<string, int> { { "sum", Make(1, 2) }, { "neg", -order.Count } };
        var commented = new Dictionary<string, int> { { "a", 1 /* why */ }, // after the entry
            { "b", 2 } };
        var verbatim = new Dictionary<string, string> { { "text", @"one
two" } };
        var three = new Table { { 1, 2, 3 } };
        var grid = new int[,] { { 1, 2 }, { 3, 4 } };
    }
}
