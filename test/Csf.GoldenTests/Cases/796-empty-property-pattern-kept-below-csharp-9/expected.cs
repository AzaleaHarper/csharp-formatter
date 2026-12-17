// Below C# 9 a bare type is no pattern (CS8400), so `Point { }` keeps its braces in an arm, a
// `case` label and a subpattern; after `is`, and with a designation or a positional list, the
// braces still go (spec § 12).
public class Point
{
    public int X { get; set; }
}

public class Shapes
{
    public int Classify(
        object o)
    {
        if (o is Point)
        {
            return 0;
        }

        if (o is Point p
            && p.X > 0)
        {
            return 1;
        }

        switch (o)
        {
            case Point { }:
            {
                return 2;
            }
        }

        return o switch
        {
            Point { } => 3,
            _ => 4,
        };
    }
}
