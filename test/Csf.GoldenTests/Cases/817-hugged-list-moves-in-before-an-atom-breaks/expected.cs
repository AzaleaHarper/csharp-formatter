namespace Goldens.AtomsLast;

public class Shipment
{
    public string Depot { get; init; }
        = "";

    public int Quantity { get; init; }

    public Shipment? Replaces { get; init; }
}

// A list hugged to `(` that fits only by breaking an atom inside it moves
// one level in, every atom whole. Where it fits hugged, it stays hugged; where
// moving in would not help, it moves in only as far as 80 columns ask.
public static class Lists
{
    public static IEnumerable<(string Depot, int Count)> Lambda(
        IEnumerable<Shipment> shipments)
    {
        return shipments.Select(
            shipmentLeavingTheDepot => (
                Depot: shipmentLeavingTheDepot.Depot,
                Count: CountOf(shipmentLeavingTheDepot)));
    }

    private static int CountOf(
        Shipment shipment)
        => shipment.Quantity;

    public static (int Count, string Where) Named(
        object value)
    {
        return value switch
        {
            Shipment shipmentForTheVanToday => (
                Count: shipmentForTheVanToday.Quantity,
                Where: shipmentForTheVanToday.Depot),
            Shipment => (Count: 1,
                         Where: ""),
            _ => (0,
                  ""),
        };
    }

    public static (int Count, string Where) Pair(
        object value)
    {
        return value switch
        {
            Shipment shipmentForTheVanThisMorning => (
                (shipmentForTheVanThisMorning.Replaces
                    ?? shipmentForTheVanThisMorning).Quantity,
                shipmentForTheVanThisMorning.Depot),
            _ => (0,
                  ""),
        };
    }
}
