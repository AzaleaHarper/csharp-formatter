// A collection expression as the value of a declaration or an assignment keeps `=` on the
// target's line and opens `[` on the next; everywhere else `[` ends the line it starts on
// (spec § 3).
using System;
using System.Collections.Generic;

namespace Openers;

public class Catalogue
{
    private int[] _sizes
        =
        [
            1,
            2,
        ];

    private int[] _none
        = [];

    public int[] Sizes { get; set; }
        =
        [
            1,
            2,
        ];

    public int[] Pair
        =>
        [
            1,
            2,
        ];

    public int[] Empty { get; }
        = [];

    public int[] Make(
        int[] more,
        Order o)
    {
        int[] local
            =
            [
                1,
                2,
            ];

        int[] spread
            =
            [
                ..local,
                ..more,
            ];

        int[][] nested
            =
            [
                [
                    1,
                ],
                [
                    2,
                    3,
                ],
            ];

        _sizes
            =
            [
                3,
                4,
            ];

        o.Tags
            =
            [
                1,
            ];

        Send(
            [
                1,
                2,
            ]);

        Send(
            []);

        Send(
            1,
            [
                2,
                3,
            ]);

        Order order
            = new()
            {
                Tags
                    =
                    [
                        1,
                        2,
                    ],
                Spare = [],
            };

        var shape
            = new
            {
                Tags
                    =
                    [
                        1,
                        2,
                    ],
            };

        Func<int[]> make
            = () =>
                [
                    1,
                    2,
                ];

        var picked
            = o.Kind switch
            {
                1
                    =>
                    [
                        1,
                    ],
                _ => [],
            };

        if (o is
            [
                1,
                ..,
            ])
        {
            return [];
        }

        return
            [
                1,
                2,
            ];
    }

    private void Send(
        params int[] sizes) { }

    private void Send(
        int first,
        int[] sizes) { }
}
