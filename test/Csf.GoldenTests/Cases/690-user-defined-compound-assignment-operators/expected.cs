// User-defined compound assignment operators (`operator +=`, `operator ++`) are
// instance members with a void result; they lay out as any operator does.
using System;

namespace Geometry;

public struct Vector
{
    public double X;

    public double Y;

    public Vector(
        double x,
        double y)
    {
        X
            = x;

        Y
            = y;
    }

    public void operator *=(
        double factor)
        => (
            X,
            Y)
            = (
                X * factor,
                Y * factor);

    public static Vector operator +(
        Vector a,
        Vector b)
        => new(
            a.X + b.X,
            a.Y + b.Y);

    public void operator ++()
    {
        X++;

        Y++;
    }

    public void operator +=(
        Vector other)
    {
        X
            += other
                .X;

        Y
            += other
                .Y;
    }

    public void operator --()
        => (
            X,
            Y)
            = (
                X - 1,
                Y - 1);

    public void operator -=(
        Vector other)
    {
        X
            -= other
                .X;

        Y
            -= other
                .Y;
    }

    public void operator /=(
        double divisor)
    {
        if (divisor == 0)
        {
            throw new DivideByZeroException(
                "a vector cannot be scaled by a divisor of zero; the caller checks first");
        }

        X
            /= divisor;

        Y
            /= divisor;
    }
}

public static class Usage
{
    public static Vector Accumulate(
        double scale,
        Vector seed,
        Vector[] steps)
    {
        var total
            = seed;

        foreach (var step in steps)
        {
            total
                += step;
        }

        total
            *= scale;

        total++;

        return total;
    }
}
