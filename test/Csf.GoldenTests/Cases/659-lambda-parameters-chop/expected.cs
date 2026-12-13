// A lambda's parameter list too long for its line chops as a method's does, one parameter
// per line one level in, `) =>` ending the last (her ruling, 2026-12-13); the body keeps its
// place, at the parameters' indent. A lambda's attributes stay on its line, and a comment in
// its list stays where it was, as in a method's. A short lambda is unchanged.
namespace Foo;

public static class Endpoints
{
    // An interpolation hole keeps its lambda on one line, however long.
    public static string Describe(
        IEnumerable<Shipment> shipments)
    {
        return $"carriers: {Apply(async (string trackingNumber, string carrierCode, CancellationToken cancellationToken) => shipments.Where(s => s.IsReady).Select(s => s.Carrier).First())}";
    }

    public static void Map(
        IEndpointRouteBuilder app)
    {
        var track
            = async (
                string trackingNumber,
                [FromQuery(Name = "carrier")] string carrierCode,
                CancellationToken cancellationToken) =>
                await Track(
                    trackingNumber,
                    carrierCode,
                    cancellationToken);

        var log
            = async (
                string trackingNumber,
                string carrierCode,
                CancellationToken cancellationToken) =>
                {
                    await Log(
                        trackingNumber,
                        carrierCode,
                        cancellationToken);
                };

        app
            .MapGet(
                "/track",
                async (
                    string trackingNumber,
                    [FromQuery(Name = "carrier")] string carrierCode,
                    CancellationToken cancellationToken) =>
                    await Track(
                        trackingNumber,
                        carrierCode,
                        cancellationToken));

        app
            .MapGet(
                "/admin",
                [Authorize] () => "secret");

        app
            .MapPost(
                "/admin/rates",
                [Authorize(Roles = "Administrator")] async (
                    RateTableUpload upload,
                    IRateTableStore store) =>
                    await store
                        .Save(
                            upload));

        Func<int, int, int, int> pick
            = (
                firstOperandWithALongName,
                secondOperandWithALongName,
                thirdOperandName) =>
                firstOperandWithALongName;

        var add
            = (int a, int b) => a + b;

        var withComment
            = (
                string trackingNumber, // the tracking number
                string carrierCode,
                CancellationToken cancellationToken) =>
                {
                    return Track(
                        trackingNumber,
                        carrierCode,
                        cancellationToken);
                };

        var labelled
            = (/* first */ int a, int b) =>
                {
                    return a + b;
                };
    }
}
