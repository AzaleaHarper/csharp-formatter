public class Headers
{
    public void Rows(
        Order order,
        string accept)
    {
        Dictionary<string, string> headers
            = new()
            {
                { "Accept", accept },
                { "X-Id", order.Id },
                { nameof(Order), $"{order.Id}" },
            };

        Dictionary<string, string> edges
            = new()
            {
                { "kkkkkkkkkkkkkkkkkkkkkkkkkkkkkkkkkkkkkkkkkkkkkkkkkkkkkk", v },
                {
                    "qqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqq",
                    v
                },
            };

        Dictionary<string, int> parts
            = new()
            {
                {
                    "sum",
                    Make(
                        1,
                        2)
                },
                { "neg", -order.Count },
            };

        Dictionary<string, int> commented
            = new()
            {
                {
                    "a",
                    1 /* why */
                }, // after the entry
                { "b", 2 },
            };

        Dictionary<string, string> verbatim
            = new()
            {
                {
                    "text",
                    @"one
two"
                },
            };

        Table three
            = new()
            {
                {
                    1,
                    2,
                    3
                },
            };

        var grid
            = new int[,]
            {
                {
                    1,
                    2,
                },
                {
                    3,
                    4,
                },
            };
    }
}
