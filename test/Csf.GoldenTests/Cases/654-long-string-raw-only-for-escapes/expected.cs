// A long string turns raw only to drop its escapes (her ruling 2026-12-13): a
// plain one stays as written, and so does one with a \u escape, which the raw
// form would write as the character itself.
namespace Goldens.Strings;

public class Messages
{
    public const string Path
        = """copy "C:\Program Files\Contoso\settings.json" to the backup folder before you upgrade""";

    public const string Plain
        = "this sentence is long enough to run well past the eighty column budget on a line of its own";

    public const string Spaced
        = "the no-break space in this sentence\u00A0stays an escape, as its author wrote it down";
}
