// A concatenation is merged into one interpolated string only where it fits
// on its line; a longer one keeps its pieces and breaks before each +, and a
// piece holding a brace (a logging template) is never merged.
namespace Goldens.Strings;

public class Notices
{
    public string Greeting(
        string name)
        => $"Hello {name}, welcome back.";

    public string Locked(
        string name)
    {
        return "The account named "
            + name
            + " has been locked after too many failed attempts to sign in";
    }

    public string Template(
        string count)
        => "Processed {Count} items for " + count;
}
