// A lambda's parameter list with a directive in it is kept exactly as written, as a method's
// is. csf used to lay it out as one text, which moved the disabled parameter's indent, and
// the round-trip check then refused the whole file.
namespace Foo;

public static class Directives
{
    public static void Map(
        IEndpointRouteBuilder app)
    {
        var track
            = (string trackingNumber,
#if DEBUG
            string debugCarrierCode,
#endif
            CancellationToken cancellationToken) =>
                {
                    return Track(
                        trackingNumber,
                        cancellationToken);
                };

        var carriers
            = (IEnumerable<Shipment> shipments,
#if !DEBUG
            string releaseRegion,
#endif
            bool ready) => shipments
                .Where(
                    s => s.IsReady == ready)
                .Select(
                    s => s
                        .Carrier)
                .First();
    }
}
