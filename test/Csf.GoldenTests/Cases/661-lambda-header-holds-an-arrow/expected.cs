// A lambda's header ends at its own arrow, not at an `=>` before it in a default value or an
// attribute's string. The cut there broke the lambda, and csf refused the file.
namespace Foo;

public static class Arrows
{
    public static void Map(
        IEndpointRouteBuilder app)
    {
        var join
            = (string first, string second, string separator = " => ") =>
                Join(
                    first,
                    separator,
                    second);

        app
            .MapGet(
                "/rates",
                [EndpointSummary("Maps a carrier => its rate table")] (
                    string carrierCode) =>
                    Rates(
                        carrierCode));
    }
}
