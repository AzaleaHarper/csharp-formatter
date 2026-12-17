// A `when` clause stays on the pattern's line while the arm fits there; an arm
// too long for its line breaks before `when`, unless only the result is too
// long, which then goes below (her ruling, 2026-12-13). The condition stays on
// one line while it fits; a compound `&&`/`||` chops by its shape. A case label
// does the same.
namespace Foo;

public static class Dispatch
{
    // An interpolation hole keeps its switch on one line, however long.
    public static string Hole(
        Shipment shipment,
        DateOnly today)
        => $"state: {shipment.State switch { ShipmentState.Delayed when shipment.EstimatedArrivalAtTheDepot < today.AddDays(-3) => 4, _ => 0, }}";

    public static int Label(
        int count,
        Shipment shipment,
        DateOnly today)
    {
        switch (shipment.State)
        {
            case ShipmentState.Ready
                when count > 3
                    && shipment.IsReady:
            {
                Log(
                    count);

                return 1;
            }
            case ShipmentState.Delayed
                when shipment.EstimatedArrivalAtTheDepot
                    < today
                        .AddDays(
                            -3):
            {
                Log(
                    count);

                return 2;
            }
            case ShipmentState.Lost
                when shipment.EstimatedArrivalAtTheDepot
                    < today
                        .AddDays(
                            -3)
                    && shipment.Priority > 2:
            {
                Log(
                    count);

                return 3;
            }
            default:
            {
                Log(
                    count);

                return 0;
            }
        }
    }

    private static void Log(
        int count) { }

    public static int Route(
        Item item,
        Shipment shipment,
        DateOnly today)
        => shipment.State switch
        {
            ShipmentState.Ready when item.IsReady => 1,
            ShipmentState.Ready
                when item
                    .Owner
                    .Name
                    .StartsWith(
                        "x")
                => 2,
            ShipmentState.Ready
                when item.Count > 3
                    && item.IsReady
                => 3,
            ShipmentState.Delayed
                when shipment.EstimatedArrival
                    < today
                        .AddDays(
                            -3)
                => 4,
            ShipmentState.Delayed
                when shipment.EstimatedArrivalAtTheDepot
                    < today
                        .AddDays(
                            -3)
                    && shipment.Priority > 2
                => 5,
            ShipmentState.Lost
                when shipment
                    .IsOverdue(
                        today)
                => Result.AVeryLongResultNameThatDoesNotFitAfterTheArrow,
            ShipmentState.Damaged
                when shipment.EstimatedArrivalAtTheDepot
                    < today
                        .AddDays(
                            -3)
                => Result.AVeryLongResultNameThatDoesNotFitAfterTheArrow,
            ShipmentState.Returned
                or ShipmentState.Refused
                or ShipmentState.ReturnedToSender
                    when shipment
                        .IsOverdueSince(
                            today)
                    => 6,
            ShipmentState.Held
                when shipment
                    .IsOverdueSinceTheLastCarrierScanWasRecordedAtTheDepot(
                        today,
                        shipment.Depot)
                => 7,
            _ => 0,
        };
}
