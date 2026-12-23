// A string the source cut into + pieces is re-cut where csf's deeper indent
// puts a piece past the line limit: the words that no longer fit move on,
// cuts that still fit stay, and the value is unchanged.
namespace Goldens.Strings;

public class Messages
{
    public void Report(
        bool verbose)
    {
        if (verbose)
        {
            Write(
                "The configuration file could not be found in any of the paths "
                    + "given on the command line, so the "
                    + "built-in defaults are used instead.");
        }

        Write(
            "This one was cut by its author "
                + "and both of its pieces still fit.");
    }

    private static void Write(
        string message) { }
}
