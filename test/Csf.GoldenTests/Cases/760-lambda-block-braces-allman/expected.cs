// A block-bodied lambda opens `{` on the line after `=>` at the indent of the line the lambda
// starts on, as any Allman block does (spec § 5, § 10): in a chopped argument list, as a
// sole argument, after `=`, inside an `if` header, as a chain link's argument, as an
// expression body, nested in another lambda, and with a chopped parameter list. An anonymous
// method's block does the same.
public class Blocks
{
    public Action<int> Handler
        => x =>
        {
            Use(
                x);
        };

    public void Run(
        List<int> items,
        Func<int, bool> check)
    {
        items
            .ForEach(
                x =>
                {
                    Use(
                        x);
                });

        Func<int, int> dbl
            = x =>
            {
                var doubled
                    = x * 2;

                return doubled;
            };

        if (Check(
            x =>
            {
                return x > 0;
            }))
        {
        }

        Register(
            "name",
            x =>
            {
                Use(
                    x);
            },
            1);

        var empty
            = x =>
            {
            };

        var curry
            = x => y =>
            {
                return x + y;
            };

        Run(
            async (
                string trackingNumber,
                CancellationToken cancellationToken) =>
            {
                await Track(
                    trackingNumber,
                    cancellationToken);
            });

        var del
            = delegate (
                int x)
            {
                return x;
            };

        Order order
            = new()
            {
                Handler
                    = x =>
                    {
                        Use(
                            x);
                    },
            };

        var doubled
            = items
                .Where(
                    x => x > 0)
                .Select(
                    x =>
                    {
                        var twice
                            = x * 2;

                        return twice;
                    })
                .ToList();
    }
}
