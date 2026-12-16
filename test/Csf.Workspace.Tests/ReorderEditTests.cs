using Microsoft.CodeAnalysis.Text;
using Xunit;

namespace Csf.Workspace.Tests;

/// <summary>
/// <see cref="ReorderEdits.Compose"/> writes a file's changes from the lists each parse of it
/// reordered, and refuses with <see cref="ReorderConflictException"/> every shape it cannot
/// compose soundly: the message names the file and the lists, since the caller shows it as
/// the reason the reorder was skipped.
/// </summary>
public sealed class ReorderEditTests
{
    private const string FilePath
        = "/repo/Calls.cs";

    // Two calls of two arguments each: the lists `x,y` at [3..6) and `p,q` at [10..13), the
    // calls `AB(x,y)` at [0..7) and `CD(p,q)` at [7..14), and the whole text as a list of the
    // two calls.
    private const string Source
        = "AB(x,y)CD(p,q)";

    private static readonly TextSpan FirstCall
        = new(
            0,
            7);

    private static readonly TextSpan FirstList
        = new(
            3,
            3);

    private static readonly TextSpan SecondCall
        = new(
            7,
            7);

    private static readonly TextSpan SecondList
        = new(
            10,
            3);

    private static readonly TextSpan Whole
        = new(
            0,
            14);

    [Fact]
    public void Compose_Places_A_Nested_List_Where_Its_Element_Moved()
    {
        // Every parse swaps the two calls; only the first parse compiles (and reorders) the
        // list inside the first call, so that list must land inside the call's new slot.
        var swappedCalls
            = Edit(
                Whole,
                "CD(p,q)AB(x,y)",
                new MovedElement(
                    FirstCall,
                    7),
                new MovedElement(
                    SecondCall,
                    0));

        var changes
            = ReorderEdits
                .Compose(
                    FilePath,
                    SourceText
                        .From(
                            Source),
                    [
                        [
                            swappedCalls,
                            Edit(
                                FirstList,
                                "y,x")
                        ],
                        [
                            swappedCalls
                        ]
                    ]);

        Assert
            .Equal(
                "CD(p,q)AB(y,x)",
                Applied(
                    changes));
    }

    [Fact]
    public void Compose_Refuses_A_List_Two_Parses_Reorder_Apart()
    {
        var reorderConflictException
            = Assert
                .Throws<ReorderConflictException>(
                    () =>
                        ReorderEdits
                            .Compose(
                                FilePath,
                                SourceText
                                    .From(
                                        Source),
                                [
                                    [
                                        Edit(
                                            FirstList,
                                            "y,x")
                                    ],
                                    [
                                        Edit(
                                            FirstList,
                                            "y, x")
                                    ]
                                ]));

        Assert
            .Contains(
                $"two parses of {FilePath} reorder the list at {FirstList} apart",
                reorderConflictException.Message);
    }

    [Fact]
    public void Compose_Refuses_A_Nested_List_Its_Element_Did_Not_Carry()
    {
        // The holder's text swaps the calls, but its element claims the first call stayed
        // put: the list inside it is not at the place the element names.
        var reorderConflictException
            = Assert
                .Throws<ReorderConflictException>(
                    () =>
                        ReorderEdits
                            .Compose(
                                FilePath,
                                SourceText
                                    .From(
                                        Source),
                                [
                                    [
                                        Edit(
                                            Whole,
                                            "CD(p,q)AB(x,y)",
                                            new MovedElement(
                                                FirstCall,
                                                0),
                                            new MovedElement(
                                                SecondCall,
                                                7)),
                                        Edit(
                                            FirstList,
                                            "y,x")
                                    ]
                                ]));

        Assert
            .Contains(
                $"the reordered list at {FirstList} in {FilePath} is not where its element moved",
                reorderConflictException.Message);
    }

    [Fact]
    public void Compose_Refuses_A_Nested_List_Outside_Every_Element_Of_Its_Holder()
    {
        // The holder records the first call as its only element, so the list inside the
        // second call has no element to be placed through.
        var reorderConflictException
            = Assert
                .Throws<ReorderConflictException>(
                    () =>
                        ReorderEdits
                            .Compose(
                                FilePath,
                                SourceText
                                    .From(
                                        Source),
                                [
                                    [
                                        Edit(
                                            Whole,
                                            "CD(p,q)AB(x,y)",
                                            new MovedElement(
                                                FirstCall,
                                                7)),
                                        Edit(
                                            SecondList,
                                            "q,p")
                                    ]
                                ]));

        Assert
            .Contains(
                $"the reordered list at {SecondList} in {FilePath} lies outside the elements of the list at {Whole}",
                reorderConflictException.Message);
    }

    [Fact]
    public void Compose_Refuses_A_Nested_List_Placed_Past_The_End_Of_Its_Holder()
    {
        var reorderConflictException
            = Assert
                .Throws<ReorderConflictException>(
                    () =>
                        ReorderEdits
                            .Compose(
                                FilePath,
                                SourceText
                                    .From(
                                        Source),
                                [
                                    [
                                        Edit(
                                            Whole,
                                            "CD(p,q)AB(x,y)",
                                            new MovedElement(
                                                FirstCall,
                                                100),
                                            new MovedElement(
                                                SecondCall,
                                                0)),
                                        Edit(
                                            FirstList,
                                            "y,x")
                                    ]
                                ]));

        Assert
            .Contains(
                "is not where its element moved",
                reorderConflictException.Message);
    }

    [Fact]
    public void Compose_Refuses_Lists_That_Overlap_Without_One_Holding_The_Other()
    {
        var reorderConflictException
            = Assert
                .Throws<ReorderConflictException>(
                    () =>
                        ReorderEdits
                            .Compose(
                                FilePath,
                                SourceText
                                    .From(
                                        Source),
                                [
                                    [
                                        Edit(
                                            FirstCall,
                                            "AB(y,x)"),
                                        Edit(
                                            new TextSpan(
                                                3,
                                                7),
                                            "y,x)CD(q")
                                    ]
                                ]));

        Assert
            .Contains(
                $"the reordered lists at {FirstCall} and {new TextSpan(3, 7)} in {FilePath} overlap",
                reorderConflictException.Message);
    }

    [Fact]
    public void Compose_Refuses_Nested_Lists_That_Land_On_Each_Other()
    {
        // Both calls pass `x,y`, and the holder's elements both claim the first slot: each
        // list inside them is where its element says, yet they are written to one place.
        const string sameArguments
            = "AB(x,y)CD(x,y)";

        var reorderConflictException
            = Assert
                .Throws<ReorderConflictException>(
                    () =>
                        ReorderEdits
                            .Compose(
                                FilePath,
                                SourceText
                                    .From(
                                        sameArguments),
                                [
                                    [
                                        Edit(
                                            Whole,
                                            sameArguments,
                                            new MovedElement(
                                                FirstCall,
                                                0),
                                            new MovedElement(
                                                SecondCall,
                                                0)),
                                        Edit(
                                            FirstList,
                                            "y,x"),
                                        Edit(
                                            SecondList,
                                            "y,x")
                                    ]
                                ]));

        Assert
            .Contains(
                $"the lists inside the reordered list at {Whole} in {FilePath} land on each other",
                reorderConflictException.Message);
    }

    [Fact]
    public void Compose_Writes_A_List_Two_Parses_Reorder_Alike_Once()
    {
        var changes
            = ReorderEdits
                .Compose(
                    FilePath,
                    SourceText
                        .From(
                            Source),
                    [
                        [
                            Edit(
                                FirstList,
                                "y,x")
                        ],
                        [
                            Edit(
                                FirstList,
                                "y,x")
                        ]
                    ]);

        Assert
            .Equal(
                "AB(y,x)CD(p,q)",
                Applied(
                    changes));
    }

    [Fact]
    public void Compose_Writes_Every_List_Any_Parse_Reorders()
    {
        var changes
            = ReorderEdits
                .Compose(
                    FilePath,
                    SourceText
                        .From(
                            Source),
                    [
                        [
                            Edit(
                                FirstList,
                                "y,x")
                        ],
                        [
                            Edit(
                                SecondList,
                                "q,p")
                        ]
                    ]);

        Assert
            .Equal(
                "AB(y,x)CD(q,p)",
                Applied(
                    changes));
    }

    private static ReorderEdit Edit(
        TextSpan span,
        string text,
        params MovedElement[] elements)
        => new(
            span,
            "family",
            text,
            elements);

    private static string Applied(
        List<TextChange> changes)
        => SourceText
            .From(
                Source)
            .WithChanges(
                changes)
            .ToString();
}
