// The `field` keyword names a property's backing store inside its accessors; it
// stays as written in a getter, a setter, an init accessor or an expression body.
using System;

namespace Ledger;

public class Account
{
    public decimal Balance
    {
        get
            => field;
        set
        {
            if (value < 0)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(value));
            }

            field
                = value;
        }
    }

    public string? Description
    {
        get
            => field
                ?? string.Empty;
        set
            => field
                = string
                    .IsNullOrWhiteSpace(
                        value)
                    ? null
                    : value
                        .Trim();
    }

    public string Label
        => field ??= $"{Owner}:{Balance}";

    public DateTime Opened
    {
        get
            => field == default
                ? DateTime.UtcNow
                : field;
        init;
    }

    public string Owner
    {
        get;
        set
            => field
                = value
                    ?.Trim()
                    ?? throw new ArgumentNullException(
                        nameof(value));
    }
        = "";

    public int Retries
    {
        get;
        set
        {
            field
                = Math
                    .Clamp(
                        value,
                        0,
                        10);

            RetriesChanged
                ?.Invoke(
                    this,
                    EventArgs.Empty);
        }
    }

    public event EventHandler? RetriesChanged;
}
