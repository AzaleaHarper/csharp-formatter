using System;
using System.Collections.Generic;
using System.Linq;

namespace Shop;

public sealed class Inventory
    : IDisposable
{
    private readonly List<int> _counts
        = new();

    public Inventory()
    {
        Seed();
    }

    public event Action? Emptied;

    public int CountEmpty()
        => _counts
            .Count(
                IsEmpty);

    private static bool IsEmpty(
        int count)
        => count == 0;

    public void Dispose()
        => Release();

    private void Release()
        => _counts
            .Clear();

    public void Handle(
        Contoso.Orders.Order order)
        => Log(
            order
                .Id);

    private void Log(
        string id)
        => _counts
            .Add(
                id
                    .Length);

    public string Name()
        => nameof(Unused);

    public override string ToString()
        => Describe();

    private string Describe()
        => $"{Header()}, {Footer()}";

    private string Header()
        => Plural(
            _counts
                .Count);

    private string Footer()
        => Plural(
            _counts
                .Sum());

    private static string Plural(
        int count)
        => count == 1
            ? "1 item"
            : $"{count} items";

    public void Watch()
        => Emptied += OnEmptied;

    private void OnEmptied()
        => _counts
            .Add(
                0);

    private void Seed()
        => _counts
            .AddRange(
                Defaults());

    private static int[] Defaults()
        => [
            1,
            2,
            3
        ];

    private void Unused()
        => _counts
            .Clear();
}
