// The target of an assignment lays out as any other value (spec § 3): an atom stays whole
// above the `=` line; a chain of two or more links breaks before it.
namespace Targets;

public class Order
{
    private readonly int[] _arr
        = new int[4];

    private int _x;

    public void Set(
        Order o,
        Owner v,
        int i)
    {
        _x
            = v.Id;

        _arr[0]
            = v.Id;

        o.Id
            = v.Id;

        o.Id
            += v.Id;

        o
            .Owner
            .Id
            = v.Id;

        o.Items[i]
            = v.Id;

        o
            .Items[i]
            .Id
            = v.Id;

        o?.Id
            = v.Id;

        o?.Items[i]
            = v.Id;

        o
            .Owner
            .Items[i]
            .Id
            = Make(
                v.Id);

        o.Id
            = Make(
                v.Id);
    }

    private int Make(
        int id)
        => id;
}
