// A pair, two atoms joined by one operator, stays whole while its line fits in 80 columns,
// what follows it included; one column past it the pair breaks before its operator as a
// chain with parts does there (her ruling 2026-12-22: the 80 column rule on any atom).
namespace Goldens.Pairs;

public class Pairs
{
    public int Arm80(
        Kind kind)
        => kind switch
        {
            Kind.FirstAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA => left + right,
            _ => 0,
        };

    public int Arm81(
        Kind kind)
        => kind switch
        {
            Kind.FirstAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA => left
                + right,
            _ => 0,
        };

    public bool Pattern80(
        object value)
    {
        return value is intAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA or long;
    }

    public bool Pattern81(
        object value)
    {
        return value is intAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA
            or long;
    }

    public int Result80(
        Kind kind)
        => kind switch
        {
            Kind.Second => leftAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA + right,
            _ => 0,
        };

    public int Result81(
        Kind kind)
        => kind switch
        {
            Kind.Second => leftAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA
                + right,
            _ => 0,
        };

    public string Return80()
    {
        return firstAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA ?? second;
    }

    public string Return81()
    {
        return firstAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA
            ?? second;
    }

    public string Ternary80()
    {
        return firstAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA == second
            ? "a"
            : "b";
    }

    public string Ternary81()
    {
        return firstAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA
            == second
            ? "a"
            : "b";
    }

    public void Value80()
    {
        var label
            = firstAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA ?? second;

        Use(label);
    }

    public void Value81()
    {
        var label
            = firstAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA
            ?? second;

        Use(label);
    }
}
