// `nameof` accepts an unbound generic type (`List<>`, `Dictionary<,>`) and a member
// reached through one; the empty type-argument list stays as written.
using System;
using System.Collections.Generic;

namespace Diagnostics;

public static class TypeNames
{
    public const string ListName
        = nameof(List<>);

    public static IReadOnlyList<string> All
        =>
        [
            nameof(List<>),
            nameof(Dictionary<,>),
            nameof(KeyValuePair<,>),
            nameof(IEnumerable<>),
            nameof(Func<,,,>),
        ];

    public static string CountName
        => nameof(List<>.Count);

    public static string DictionaryName
        => nameof(Dictionary<,>);

    public static string EnumeratorName
        => nameof(Dictionary<,>.Enumerator);

    public static string Describe(
        object value)
        => value switch
        {
            List<int> => nameof(List<>),
            Dictionary<string, int> => nameof(Dictionary<,>),
            _ => nameof(Nullable<>),
        };
}
