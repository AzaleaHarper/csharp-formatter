// A comment or directive in the parameter list of a lambda whose body fits its line is placed
// by the list's own layout, as a method's is: after a line comment or with a directive each
// parameter goes on a line of its own and the body below; a block comment stays where it was.
// csf used to keep such a lambda as one text, which left the parameters after a line comment
// at a stray indent and made the round-trip check refuse a file with a directive in the list.
// A comment outside the list (here after the arrow) still keeps the lambda as written.
namespace Foo;

public static class InlineLambdas
{
    public static void Map(
        IEndpointRouteBuilder app)
    {
        var add
            = (
                int a, // the first
                int b) =>
                a + b;

        var labelled
            = (/* first */ int a, int b) => a + b;

        var track
            = (
                string trackingNumber,
                /* carrier */ string carrierCodeWithALongName,
                CancellationToken token) =>
                1;

        var carriers
            = (IEnumerable<Shipment> shipments,
#if !DEBUG
            string releaseRegion,
#endif
            bool ready) =>
                shipments
                    .Count();

        var noted
            = (int a, int b) => /* the sum */ a + b;

        app
            .MapGet(
                "/sum",
                (
                    int a, // the first
                    int b) =>
                    a + b);
    }
}
