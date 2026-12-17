// An index with parts chops as an argument list does (spec § 3, exception 3). A lone tuple
// key opens on the bracket's line, `[(`, its items one level in and `)]` hugging the last,
// in a statement and in an initializer alike; once an initializer entry's key breaks, its
// `=` takes the next line as a statement's does. An atom key keeps its entry on one line.
using System.Collections.Generic;

public enum Purpose
{
    Invitation,
    Recovery,
}

public class Tokens
{
    public Dictionary<(string Name, Purpose Purpose), int> Limits()
        => new()
        {
            [(
                nameof(Tokens.Limits),
                Purpose.Invitation)]
                = 1,
            ["plain"] = 2,
            [
                Key(
                    1,
                    2)]
                = 3,
        };

    private static string Key(
        int a,
        int b)
        => "";

    public int Lookup(
        Dictionary<(string, Purpose), int> limits)
    {
        limits[(
            nameof(Tokens.Limits),
            Purpose.Invitation)]
            = 4;

        return limits[(
            nameof(Tokens.Limits),
            Purpose.Invitation)];
    }
}
