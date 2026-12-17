using System;

public class Lambdas
{
    public Action<int> Act4
        = x => _items
            .Add(
                x);

    public Func<int, int> Dbl
        = x =>
            {
                var doubled
                    = x * 2;

                return doubled;
            };

    public Func<Order, int> F4
        = o => o.Check(1) + 1;

    public Func<int, int> L2
        = x => Add(
            Add(
                x,
                1),
            2);

    public void Register()
    {
        Register(
            x => x
                .Name);

        Register(
            x => x
                .Owner
                .Name);

        Register(
            x => x.A && x.B);

        Register(
            x => x
                .A
                && x
                    .B
                && x
                    .C);

        Register(
            x => Use(
                x));

        Register(
            x => (
                x,
                1));

        Register(
            x => new
            {
                x.Id,
                x.Name,
            });

        if (Check(
            x =>
                {
                    return x > 0;
                }))
        {
        }

        var kept
            = items
                .Where(
                    x => x
                        .IsActive)
                .Select(
                    x => x
                        .Id);
    }
}
