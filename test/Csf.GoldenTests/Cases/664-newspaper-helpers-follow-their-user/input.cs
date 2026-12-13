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

    private static string Plural(int count) => count == 1 ? "1 item" : $"{count} items";

    public void Dispose() => Release();

    public override string ToString() => Describe();

    private void Log(string id) => _counts.Add(id.Length);

    public int CountEmpty() => _counts.Count(IsEmpty);

    private string Describe() => $"{Header()}, {Footer()}";

    public void Watch() => Emptied += OnEmptied;

    private void Unused() => _counts.Clear();

    private void Release() => _counts.Clear();

    private string Footer() => Plural(_counts.Sum());

    private string Header() => Plural(_counts.Count);

    public string Name() => nameof(Unused);

    private void OnEmptied() => _counts.Add(0);

    public void Handle(Contoso.Orders.Order order) => Log(order.Id);
}
