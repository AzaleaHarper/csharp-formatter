public delegate void Handler(
    int value);

public enum Color
{
    Red,
    Green,
}

public interface IShape
{
    double Area();
}

public record Point(
    int X);

public class Square
    : IShape
{
    public double Side { get; set; }

    public double Area()
        => Side * Side;
}

public struct Size
{
    public int Width;
}

namespace Inner
{
    public class Nested { }
}
