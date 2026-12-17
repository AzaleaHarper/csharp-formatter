using System;

namespace Foo;

public closed record class GateState;

public sealed record Open(
    int Width)
    : GateState;

public sealed record Shut
    : GateState;

public sealed record Jammed(
    string Reason)
    : GateState;

public closed class Shape
{
    public sealed class Circle
        : Shape { }

    public sealed class Square
        : Shape { }
}

public static class Gates
{
    public static int Code(
        GateState state)
    {
        var code
            = -1;

        switch (state)
        {
            case Shut:
            {
                code
                    = 0;

                break;
            }
            case Open:
            {
                code
                    = 1;

                break;
            }
            case Jammed:
            {
                code
                    = 2;

                break;
            }
        }

        return code;
    }

    public static string Kind(
        Shape shape)
        => shape switch
        {
            Shape.Circle => "circle",
            Shape.Square => "square",
        };

    public static void Report(
        GateState state)
    {
        switch (state)
        {
            case Shut:
            {
                Console
                    .WriteLine(
                        "shut");

                break;
            }
            case Open open:
            {
                Console
                    .WriteLine(
                        open
                            .Width);

                break;
            }
            case Jammed jammed:
            {
                Console
                    .WriteLine(
                        jammed
                            .Reason);

                break;
            }
        }
    }

    public static string Show(
        GateState state)
        => state switch
        {
            Shut => "shut",
            Open open => $"open {open.Width}",
            Jammed jammed => jammed
                .Reason,
        };
}
