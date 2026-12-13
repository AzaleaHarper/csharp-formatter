using System;
using System.Collections.Generic;
using System.Linq;

namespace Shop;

public sealed class Inventory : IDisposable
{
    private readonly List<int> _counts = new();

    public event Action? Emptied;

    public Inventory()
    {
        Seed();
    }

    private static int[] Defaults() => [1, 2, 3];

    private void Seed() => _counts.AddRange(Defaults());

    private static bool IsEmpty(int count) => count == 0;

    public void Dispose() => Release();

    public override string ToString() => Describe();

    private void Log(string id) => _counts.Add(id.Length);

    public int CountEmpty() => _counts.Count(IsEmpty);

    private string Describe() => $"{_counts.Count} items";

    public void Watch() => Emptied += OnEmptied;

    private void Unused() => _counts.Clear();

    private void Release() => _counts.Clear();

    public string Name() => nameof(Unused);

    private void OnEmptied() => _counts.Add(0);

    public void Handle(Contoso.Orders.Order order) => Log(order.Id);
}
