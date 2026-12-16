using System;

interface IShape<TSelf> where TSelf : IShape<TSelf>
{
    static abstract TSelf Zero { get; }
    static abstract TSelf operator +(TSelf left, TSelf right);
    static virtual int Sides => 0;
    double Area();
    string Describe() { return $"{Area():F1} over {TSelf.Sides} sides"; }
}

readonly struct Square : IShape<Square>
{
    public double Side{get;}
    public Square(double side) => Side = side;
    public static Square Zero => new Square(0);
    public static Square operator +(Square left, Square right) => new Square(left.Side + right.Side);
    public static int Sides => 4;
    public double Area() => Side * Side;
}
