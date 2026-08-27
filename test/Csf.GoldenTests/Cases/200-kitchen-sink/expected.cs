// Copyright 2026 Example.
#nullable enable
using System;
using System.Threading;
using System.Threading.Tasks;

[assembly: System.CLSCompliant(
    true)]

namespace Csf.Examples;

/// <summary>Kitchen-sink fixture — exercises Plan-2 formatting rules.</summary>
[System.Diagnostics.CodeAnalysis.SuppressMessage(
    "X",
    "Y")]
public sealed class KitchenSink<TValue, TError>
    : IDisposable,
    IEquatable<KitchenSink<TValue, TError>>
    where TValue : notnull
    where TError : Exception
{
    private const int MaxAttempts
        = 3;

    private static readonly Guid Marker
        = Guid.NewGuid();

    private readonly int _count;

    private readonly TValue _value;

    public KitchenSink(
        int count,
        TValue value)
    {
        _value
            = value;

        _count
            = count;
    }

    public KitchenSink(
        TValue value)
        : this(
            0,
            value) { }

    public Guid Id { get; init; }

    public event EventHandler? Updated;

    public void Dispose() { }

    public async Task<int> ComputeAsync(
        int x,
        int y,
        CancellationToken cancellationToken = default)
    {
        if (x < 0
            || y < 0)
        {
            throw new ArgumentOutOfRangeException();
        }

        if (x == 0)
        {
            return 0;
        }

        var sum
            = x + y;

        var labels
            = new[]
            {
                "a",
                "b",
                "c",
            };

        var span
            = labels[1..^1];

        var range
            = 0..sum;

        var checkedValue
            = checked(x + y);

        var greeting
            = $"hello {x}, {y:N2}";

        var lambda
            = (int a, int b) => a + b;

        var tuple
            = (
                X: x,
                Y: y);

        var category
            = sum switch
            {
                0 => "zero",
                < 10 => "small",
                _ => "large",
            };

        var matched
            = sum is > 0
            and < 100;

        foreach (var label in labels)
        {
            sum++;
        }

        for (
            var i
                = 0;
            i < MaxAttempts;
            i++)
        {
            sum
                += i;
        }

        while (sum > 0)
        {
            sum--;
        }

        try
        {
            await Task.Yield();
        }
        catch (Exception)
        {
            throw;
        }
        finally
        {
            sum
                = 0;
        }

        using (CancellationTokenSource cts = new())
        {
            cancellationToken
                = cts
                    .Token;
        }

        return sum;
    }

    public bool Equals(
        KitchenSink<TValue, TError>? other)
    {
        return other is not null
            && _count == other._count;
    }

    public override bool Equals(
        object? obj)
    {
        return obj is KitchenSink<TValue, TError> other
            && Equals(
                other);
    }

    public override int GetHashCode()
    {
        return _count
            .GetHashCode();
    }
#region Nested types
    public enum Status : byte
    {
        None,
        Pending,
        Done,
    }

    public delegate Task<int> AsyncCallback(
        int x,
        CancellationToken cancellationToken);

    public sealed record Snapshot(
        int Count,
        Guid Id);

    private sealed class InnerHelper
    {
        public int Value { get; init; }
    }
#endregion
}
