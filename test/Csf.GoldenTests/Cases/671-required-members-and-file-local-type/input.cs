using System;
using System.Diagnostics.CodeAnalysis;

file sealed class Clock { public DateTime Now => DateTime.UtcNow; }

file enum Kind{ Plain, Fancy }

public class Order
{
    public required string Id { get; init; } public required int Quantity{get;set;}
    public string? Note { get; init; }
    [SetsRequiredMembers] public Order(string id){ Id=id; Quantity=1; }
    public Order() { }
    public static Order Create() => new Order { Id = "a", Quantity = 2, Note = new Clock().Now.ToString() + Kind.Fancy };
}
