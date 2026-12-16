internal interface IShape<TSelf>
    where TSelf : IShape<TSelf>
{
    virtual static int Sides
        => 0;

    abstract static TSelf Zero { get; }

    abstract static TSelf operator +(
        TSelf left,
        TSelf right);

    double Area();

    string Describe()
    {
        return $"{Area():F1} over {TSelf.Sides} sides";
    }
}

internal readonly struct Square
    : IShape<Square>
{
    public Square(
        double side)
        => Side = side;

    public double Side { get; }

    public static int Sides
        => 4;

    public static Square Zero
        => new Square(
            0);

    public static Square operator +(
        Square left,
        Square right)
        => new Square(
            left.Side + right.Side);

    public double Area()
        => Side * Side;
}
