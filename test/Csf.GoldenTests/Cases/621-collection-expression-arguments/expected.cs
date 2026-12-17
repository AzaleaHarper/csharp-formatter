using System;
using System.Collections.Generic;
using System.Globalization;

namespace Foo;

public class Bar
{
    private static readonly IEqualityComparer<string> C
        = StringComparer.Ordinal;

    private readonly HashSet<string> _names
        =
        [
            with(
                StringComparer.OrdinalIgnoreCase),
            "a",
        ];

    public HashSet<string> Inline
        =>
        [
            with(
                StringComparer.OrdinalIgnoreCase),
            "a",
        ];

    public int Binary(
        IEnumerable<string> rest)
        => Count(
            [
                with(
                    C),
                ..rest,
            ])
        + Count(
            [
                with(
                    C),
            ]);

    public int Checked()
        => checked(Count(
            [
                with(
                    C),
                "a",
            ])
            + 1);

    public string Concat()
        => "n="
        + Count(
            [
                with(
                    C),
                "a",
            ]);

    public bool Logical()
        => Count(
            [
                with(
                    C),
                "a",
            ])
        > 0
        && Has(
            [
                with(
                    C),
            ]);

    private static bool Has(
        HashSet<string> names)
        => names.Count > 0;

    public void M(
        bool flag,
        IEnumerable<string> rest)
    {
        List<int> sized
            =
            [
                with(
                    capacity: 10),
            ];

        Dictionary<string, int> two
            =
            [
                with(
                    3,
                    StringComparer.Create(
                        CultureInfo.InvariantCulture,
                        true)),
            ];

        HashSet<string> spread
            =
            [
                with(
                    StringComparer.Ordinal),
                "x",
                ..rest,
            ];

        Use(
            [
                with(
                    StringComparer.Ordinal),
                "x",
            ]);

        HashSet<string> picked
            = flag
            ? [
                with(
                    StringComparer.Ordinal),
                "x",
            ]
            : [];

        HashSet<string> commented
            =
            [
                // comparer first
                with(
                    StringComparer.Ordinal), // trailing
                "x",
            ];
    }

    private void Use(
        HashSet<string> names) { }

    public int Thrown(
        bool f)
        => f
        ? 1
        : throw new ArgumentException(
            Count(
                [
                    with(
                        C),
                    "a",
                ])
                .ToString(
                    CultureInfo.InvariantCulture));

    private static int Count(
        HashSet<string> names)
        => names.Count;

    public IEnumerable<HashSet<string>> Yielded()
    {
        yield return
            [
                with(
                    C),
                "a",
            ];
    }
}
