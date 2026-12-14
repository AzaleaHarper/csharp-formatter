// A tuple type too long for its line chops as a generic argument list does, one element per
// line, and a declaration's name goes one level deeper than the elements (her ruling,
// 2026-12-13). A tuple type that fits stays on its line, and a method's return type stays
// on the method's line, however long.
namespace Foo;

public sealed class Notifications
    : IHandler<(ShipmentEventType EventType, NotificationKind Notification)>
{
    private readonly (
        ShipmentEventType EventType,
        NotificationKind Notification)[]
            notificationMappings
                = [];

    // The outer list chops first; the tuple in it only because its line is still too long.
    private readonly Dictionary<
        string,
        (
            ShipmentEventType EventTypeOfTheShipment,
            NotificationKind NotificationOfTheEvent)>
            byCarrier
                = new();

    private readonly (int Index, string Name) shortPair;

    public (
        ShipmentEventType EventTypeOfTheShipment,
        NotificationKind Notification)?
            LastMapping { get; set; }

    public void Apply(
        (
            ShipmentEventType EventTypeOfTheShipment,
            NotificationKind Notification)
                mapping)
    {
        (
            ShipmentEventType EventTypeOfTheShipment,
            NotificationKind Notification)
                current
                    = default;

        Use(
            current);

        Use(
            mapping);
    }

    private static void Use(
        (ShipmentEventType, NotificationKind) mapping) { }

    private (ShipmentEventType EventTypeOfTheShipment, NotificationKind NotificationOfTheEvent) Lookup(
        int index)
        => notificationMappings[index];
}
