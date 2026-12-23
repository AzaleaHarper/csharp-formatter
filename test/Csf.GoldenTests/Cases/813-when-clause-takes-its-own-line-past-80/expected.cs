namespace Goldens.When;

public class Order
{
    public bool IsReady { get; init; }

    public bool IsReadyForCollectionAtTheDepotNow { get; init; }

    public bool IsReadyForCollectionAtTheDepotsNow { get; init; }

    public int Quantity { get; init; }
}

public static class Arms
{
    // An atom condition: a line of 80 columns keeps the clause; at 81 it moves.
    public static string Atom(
        object value)
        => value switch
        {
            Order shipment when shipment.IsReady => "ready for the van at dock",
            _ => "other",
        };

    public static string AtomPast(
        object value)
        => value switch
        {
            Order shipment
                when shipment.IsReady
                => "ready for the vans at dock",
            _ => "other",
        };

    public static string Describe(
        int quantity,
        int limit,
        bool ready)
        => "";

    // A pair condition, the same way.
    public static string Pair(
        object value,
        int limit)
        => value switch
        {
            Order shipment when shipment.Quantity > limit => "large, for a van",
            _ => "other",
        };

    public static string PairPast(
        object value,
        int limit)
        => value switch
        {
            Order shipment
                when shipment.Quantity > limit
                => "larger, for a van",
            _ => "other",
        };

    // Only the result's first line counts: a call that breaks keeps the clause.
    public static string Result(
        object value,
        int limit)
        => value switch
        {
            Order shipment when shipment.IsReady => Describe(
                shipment.Quantity,
                limit,
                true),
            _ => "other",
        };
}

public static class Labels
{
    public static int Label(
        object value)
    {
        var seen
            = 0;

        switch (value)
        {
            case Order shipment when shipment.IsReadyForCollectionAtTheDepotNow:
            {
                seen++;

                return seen;
            }
            case Order shipment
                when shipment.IsReadyForCollectionAtTheDepotsNow:
            {
                seen--;

                return seen;
            }
            default:
            {
                return seen;
            }
        }
    }
}
