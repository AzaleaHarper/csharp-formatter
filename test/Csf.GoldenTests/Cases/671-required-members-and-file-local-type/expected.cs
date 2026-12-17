using System;
using System.Diagnostics.CodeAnalysis;

sealed file class Clock
{
    public DateTime Now
        => DateTime.UtcNow;
}

file enum Kind
{
    Plain,
    Fancy,
}

public class Order
{
    public Order() { }

    [SetsRequiredMembers]
    public Order(
        string id)
    {
        Id
            = id;

        Quantity
            = 1;
    }

    public required string Id { get; init; }

    public string? Note { get; init; }

    public required int Quantity { get; set; }

    public static Order Create()
        => new Order
        {
            Id = "a",
            Note
                = new Clock()
                    .Now
                    .ToString()
                + Kind.Fancy,
            Quantity = 2,
        };
}
