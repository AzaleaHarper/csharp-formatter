// An empty property pattern goes from a pattern that still says what it matches (spec § 12):
// `Point(1, 2) { }` to `Point(1, 2)`, `is Point { }` to `is Point`, `Point { } p` to `Point p`.
// A bare `{ }` is the not-null test and stays, as does a `{ }` holding a comment.
namespace Patterns;

public record Point(
    int X,
    int Y);

public class Shapes
{
    public int Classify(
        object o)
    {
        if (o is Point(
            0,
            0))
        {
            return 0;
        }

        if (o is Point p
            && p.X > 0)
        {
            return 1;
        }

        if (o is Point(
            1,
            2) q)
        {
            return q.Y;
        }

        if (o is not Point)
        {
            return 2;
        }

        if (o is { })
        {
            return 3;
        }

        if (o is { } anything)
        {
            return 4;
        }

        if (o is Point { } /* any point */)
        {
            return 5;
        }

        switch (o)
        {
            case Point:
            {
                return 6;
            }
            case (
                1,
                2):
            {
                return 7;
            }
        }

        return o switch
        {
            Point
                when o is
                {
                    Inner: Point,
                }
                => 8,
            { } => 9,
            _ => 10,
        };
    }
}
