namespace Foo.Shapes
{
    public record Circle(
        double Radius);

    public record Square(
        double Side);

    public union Shape(
        Circle,
        Square)
    {
        public bool IsRound
            => this is Circle;
    }

    public class Canvas { }
}

namespace Foo.Units
{
    internal union Length(
        int,
        double);

    public union Angle(
        float,
        double);
}
