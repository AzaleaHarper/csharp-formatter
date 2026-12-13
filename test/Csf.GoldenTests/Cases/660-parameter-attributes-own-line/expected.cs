// An inline attribute that pushes a parameter past 80 goes on a line of its own above it, at
// the parameter's indent (her ruling, 2026-12-13); attribute lists too long together go one
// per line. A parameter that fits keeps its attribute beside it, and one with a comment
// between its attribute and its type stays as it was.
namespace Foo;

public sealed class LabelPrinter(
    [FromKeyedServices("thermal-label-printer")]
    IPrinterConnection printerConnection)
{
    public void Keep(
        [FromQuery(Name = "carrier-code-for-the-shipment")] /* kept */ string
            carrierCode) { }

    public void Log(
        string message,
        [CallerMemberName]
        string callerMemberNameOfTheMethodThatLoggedIt = "") { }

    public void Lookup(
        [FromQuery(Name = "carrier-code-for-the-shipment")]
        [Required]
        [StringLength(12, MinimumLength = 2)]
        string carrierCode) { }

    public void Map(
        IEndpointRouteBuilder app)
    {
        app
            .MapGet(
                "/track",
                async (
                    [FromQuery(Name = "carrier-code-for-the-shipment")]
                    string carrierCode,
                    CancellationToken cancellationToken) =>
                    await Track(
                        carrierCode,
                        cancellationToken));
    }

    public void Print(
        [FromRoute] int id,
        [FromServices] ILabelStore store) { }
}

public sealed record Shipment(
    [property: JsonPropertyName("tracking_number_of_the_shipment")]
    string TrackingNumber);
