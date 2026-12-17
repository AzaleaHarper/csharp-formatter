using System;
using System.Collections.Generic;

internal interface IProducer<out T>
{
    T Produce();

    IEnumerable<T> ProduceMany();
}

internal interface IConsumer<in T>
{
    void Consume(
        T item);

    void ConsumeMany(
        IEnumerable<T> items);
}

internal interface IPipe<in TIn, out TOut>
    : IConsumer<TIn>,
    IProducer<TOut> { }

internal delegate TOut Convert<in TIn, out TOut>(
    TIn input);

internal class Upper
    : IPipe<object, string>
{
    private readonly List<string> seen
        = new();

    public void Consume(
        object item)
    {
        seen
            .Add(
                item
                    .ToString()!
                    .ToUpperInvariant());
    }

    public void ConsumeMany(
        IEnumerable<object> items)
    {
        foreach (var item in items)
        {
            Consume(
                item);
        }
    }

    public string Produce()
        => seen.Count == 0
            ? ""
            : seen[^1];

    public IEnumerable<string> ProduceMany()
        => seen;

    public static void Use()
    {
        IProducer<object> widened
            = new Upper();

        IConsumer<string> narrowed
            = new Upper();

        Convert<string, object> c
            = s => s;

        Console
            .WriteLine(
                widened
                    .Produce());

        Console
            .WriteLine(
                c(
                    "x"));

        narrowed
            .Consume(
                "y");
    }
}
