namespace Foo;

public class Kinds
{
    public bool Matches(
        bool flag,
        System.Collections.Generic.List<object> items,
        int kind,
        bool other,
        object parent)
        => kind switch
        {
            1 =>
                parent is string
                && flag
                && other,
            2 =>
                flag
                || other
                || parent is null,
            3 =>
                items.Count > 0
                && items[0] is not null,
            4 =>
                flag
                && other,
            _ => false,
        };

    public string NameOf(
        object member)
        => member switch
        {
            string text =>
                text
                    .Trim()
                    .Normalize()
                    .ToUpperInvariant()
                    .Split(
                        ',')
                    .FirstOrDefault()
                    ?.Trim()
                ?? "",
            System.Uri uri =>
                uri
                    .Host
                ?? "",
            _ => "",
        };
}
