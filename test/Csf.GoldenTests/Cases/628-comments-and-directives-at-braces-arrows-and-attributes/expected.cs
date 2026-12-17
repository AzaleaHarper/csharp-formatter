using System;
using System.Collections.Generic;

[assembly: CLSCompliant(true)] // checked by the build

// keep in step with the analyzers
namespace Foo;

// Comments and directives between a header and its `{`, before an assignment operator,
// around a switch arm's `=>`, between attributes and a member, and around an attribute's
// closing bracket keep their places. A nullable element type stays glued to its rank.
public class Channel
{
    private const string Prefix
        = "chan:";

    private readonly Queue<string> _queue
        = new();

    private Node? _root;
#pragma warning disable CS0618 // the attribute is obsolete
    [Obsolete("use Send")]
#pragma warning restore CS0618 // the attribute is obsolete
    public static readonly int Legacy
        = 1;
#pragma warning disable CA1822 // Mark members as static
    public void Write(
        string message)
#pragma warning restore CA1822 // Mark members as static
    {
        if (!_queue
            .TryPeek(
                out _))
        // only reason this would fail with an unbounded queue
        // is that the channel is closed
        {
            throw new InvalidOperationException();
        }

        _queue
            .Enqueue(
                message);
    }

    public void Route(
        int depth)
    {
        var node
            = _root;

        for (
            var i = 0;
            i < depth;
            i++)
        {
            node
                = node!
                    .Children[i]
                    // a missing child copies its parent
                    ??= new Node(
                        node
                            .Id);
        }
    }

    public static int Weight(
        int size,
        bool urgent)
        => size switch
        {
            > 100 when urgent =>
                // urgent large messages jump the queue
                Boost(
                    size,
                    urgent),
            > 10 => // medium
                size * 2,
            _ => size,
        };

    public string Key(
        string name)
        => $"{Prefix}{name}";

    public object?[] Snapshot(
        object?[] extra)
    {
        var copy
            = new object?[extra.Length];

        return copy;
    }

    public void Drain(
        bool ready)
    {
        Write(
            "start");

        if (ready)
        {
            return;
        }

        Write(
            "not ready");
    }

    public void Close(
        bool flush)
    {
        if (flush)
        // flushing first keeps the order
        {
            _queue
                .Clear();
        }
    }

    private static int Boost(
        int size,
        bool urgent)
        => urgent
            ? size * 10
            : size;

    private sealed record Node(
        int Id)
    {
        public Node?[] Children { get; }
            = new Node?[10];
    }
}
