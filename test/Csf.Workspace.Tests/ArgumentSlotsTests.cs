using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Csf.Workspace.Tests;

/// <summary>
/// <see cref="ArgumentSlots"/> maps the written arguments of a call to the slots they take
/// once the callee's parameters move; the planner and the rewriter share it so they agree on
/// where every argument goes.
/// </summary>
public sealed class ArgumentSlotsTests
{
    // A plain callee: three parameters, none `params`.
    private const string Plain
        = "void M(int a, int b, int c)";

    // A callee whose last parameter takes the trailing arguments.
    private const string WithParams
        = "void M(int a, int b, params int[] rest)";

    [Fact]
    public void Bind_Counts_The_Receiver_Of_A_Reduced_Call_Through_The_Shift()
    {
        var bindings
            = new ArgumentSlots()
                .Bind(
                    Arguments(
                        "(1, 2)"),
                    Method(
                        Plain),
                    indexShift: 1);

        Assert
            .Equal(
                [
                    1,
                    2
                ],
                ParameterIndexes(
                    bindings));
    }

    [Fact]
    public void Bind_Is_Null_When_A_Named_Argument_Names_No_Parameter()
        => Assert
            .Null(
                new ArgumentSlots()
                    .Bind(
                        Arguments(
                            "(1, nope: 2)"),
                        Method(
                            Plain),
                        indexShift: 0));

    [Fact]
    public void Bind_Maps_A_Positional_Argument_By_Position_And_A_Named_One_By_Name()
    {
        var bindings
            = new ArgumentSlots()
                .Bind(
                    Arguments(
                        "(1, c: 3, b: 2)"),
                    Method(
                        Plain),
                    indexShift: 0);

        Assert
            .Equal(
                [
                    0,
                    2,
                    1
                ],
                ParameterIndexes(
                    bindings));
    }

    private static int[] ParameterIndexes(
        ArgumentBinding[]? bindings)
        => Assert
            .IsType<ArgumentBinding[]>(
                bindings)
            .Select(
                binding => binding
                    .ParameterIndex)
            .ToArray();

    [Theory]
    [InlineData(
        new int[] { },
        true)]
    [InlineData(
        new[]
        {
            0
        },
        true)]
    [InlineData(
        new[]
        {
            1,
            0,
            2,
        },
        true)]
    [InlineData(
        new[]
        {
            0,
            0,
        },
        false)]
    [InlineData(
        new[]
        {
            0,
            2,
        },
        false)]
    [InlineData(
        new[]
        {
            -1,
            0,
        },
        false)]
    public void IsPermutation_Accepts_Exactly_The_Rearrangements_Of_Every_Index(
        int[] candidate,
        bool expected)
        => Assert
            .Equal(
                expected,
                ArgumentSlots
                    .IsPermutation(
                        candidate));

    [Fact]
    public void Named_Keeps_The_Params_Tail_Where_It_Was()
        => Assert
            .Equal(
                [
                    1,
                    0,
                    2,
                    3
                ],
                ArgumentSlots
                    .Named(
                        Bound(
                            WithParams,
                            "(1, 2, 3, 4)"),
                        Method(
                            WithParams),
                        permutation: [
                            1,
                            0,
                            2
                        ]));

    [Fact]
    public void Named_Orders_The_Arguments_By_Their_Parameters_New_Indexes()
        => Assert
            .Equal(
                [
                    1,
                    0
                ],
                ArgumentSlots
                    .Named(
                        Bound(
                            Plain,
                            "(a: 1, c: 3)"),
                        Method(
                            Plain),
                        permutation: [
                            1,
                            2,
                            0
                        ]));

    [Fact]
    public void Of_Falls_Back_To_The_Named_Slots_When_An_Argument_Is_Named()
        => Assert
            .Equal(
                [
                    1,
                    0
                ],
                new ArgumentSlots()
                    .Of(
                        Arguments(
                            "(a: 1, c: 3)"),
                        Method(
                            Plain),
                        indexShift: 0,
                        permutation: [
                            1,
                            2,
                            0
                        ])!);

    [Fact]
    public void Of_Is_Null_When_An_Argument_Binds_To_No_Parameter()
        => Assert
            .Null(
                new ArgumentSlots()
                    .Of(
                        Arguments(
                            "(1, nope: 2)"),
                        Method(
                            Plain),
                        indexShift: 0,
                        permutation: [
                            1,
                            0,
                            2
                        ]));

    [Fact]
    public void Of_Permutes_A_Positional_Call_In_Place()
        => Assert
            .Equal(
                [
                    1,
                    0,
                    2
                ],
                new ArgumentSlots()
                    .Of(
                        Arguments(
                            "(1, 2, 3)"),
                        Method(
                            Plain),
                        indexShift: 0,
                        permutation: [
                            1,
                            0,
                            2
                        ])!);

    [Fact]
    public void ParameterIndexOfName_Answers_Alike_For_Every_Name_Of_One_Callee()
    {
        // One callee is asked for several names in turn; the second lookup reuses what the
        // first built and must not answer with the first name's index.
        ArgumentSlots argumentSlots
            = new();

        var callee
            = Method(
                Plain);

        Assert
            .Equal(
                1,
                argumentSlots
                    .ParameterIndexOfName(
                        callee,
                        "b"));

        Assert
            .Equal(
                0,
                argumentSlots
                    .ParameterIndexOfName(
                        callee,
                        "a"));

        Assert
            .Equal(
                -1,
                argumentSlots
                    .ParameterIndexOfName(
                        callee,
                        "rest"));
    }

    [Theory]
    [InlineData(
        "a",
        0)]
    [InlineData(
        "c",
        2)]
    [InlineData(
        "A",
        -1)]
    [InlineData(
        "missing",
        -1)]
    public void ParameterIndexOfName_Finds_A_Parameter_By_Its_Exact_Name(
        string name,
        int expected)
        => Assert
            .Equal(
                expected,
                new ArgumentSlots()
                    .ParameterIndexOfName(
                        Method(
                            Plain),
                        name));

    [Fact]
    public void ParamsBoundary_Is_The_Argument_Count_When_Nothing_Feeds_The_Params_Tail()
        => Assert
            .Equal(
                2,
                ArgumentSlots
                    .ParamsBoundary(
                        Bound(
                            WithParams,
                            "(1, 2)"),
                        Method(
                            WithParams)));

    [Fact]
    public void ParamsBoundary_Is_The_Argument_Count_Without_A_Params_Parameter()
        => Assert
            .Equal(
                3,
                ArgumentSlots
                    .ParamsBoundary(
                        Bound(
                            Plain,
                            "(1, 2, 3)"),
                        Method(
                            Plain)));

    [Fact]
    public void ParamsBoundary_Is_Where_The_Arguments_Feeding_The_Params_Tail_Start()
        => Assert
            .Equal(
                2,
                ArgumentSlots
                    .ParamsBoundary(
                        Bound(
                            WithParams,
                            "(1, 2, 3, 4)"),
                        Method(
                            WithParams)));

    [Fact]
    public void Positional_Is_Null_When_An_Argument_Is_Named()
        => Assert
            .Null(
                ArgumentSlots
                    .Positional(
                        Bound(
                            Plain,
                            "(1, b: 2)"),
                        indexShift: 0,
                        permutation: [
                            1,
                            0,
                            2
                        ]));

    [Fact]
    public void Positional_Is_Null_When_The_Reorder_Moves_An_Argument_Past_The_Written_Run()
        => Assert
            .Null(
                ArgumentSlots
                    .Positional(
                        Bound(
                            Plain,
                            "(1)"),
                        indexShift: 0,
                        permutation: [
                            1,
                            0,
                            2
                        ]));

    [Fact]
    public void Positional_Moves_Each_Argument_To_Its_Parameters_New_Index()
        => Assert
            .Equal(
                [
                    2,
                    0,
                    1
                ],
                ArgumentSlots
                    .Positional(
                        Bound(
                            Plain,
                            "(1, 2, 3)"),
                        indexShift: 0,
                        permutation: [
                            2,
                            0,
                            1
                        ])!);

    [Fact]
    public void Positional_Takes_The_Receiver_Shift_Off_The_New_Index()
        => Assert
            .Equal(
                [
                    1,
                    0
                ],
                ArgumentSlots
                    .Positional(
                        Bound(
                            declaration: Plain,
                            indexShift: 1,
                            list: "(1, 2)"),
                        indexShift: 1,
                        permutation: [
                            0,
                            2,
                            1
                        ])!);

    private static ArgumentBinding[] Bound(
        string declaration,
        string list,
        int indexShift = 0)
        => new ArgumentSlots()
            .Bind(
                Arguments(
                    list),
                Method(
                    declaration),
                indexShift)!;

    private static SeparatedSyntaxList<ArgumentSyntax> Arguments(
        string list)
        => SyntaxFactory
            .ParseArgumentList(
                list)
            .Arguments;

    private static IMethodSymbol Method(
        string declaration)
    {
        var syntaxTree
            = CSharpSyntaxTree
                .ParseText(
                    $"class C {{ {declaration} {{ }} }}");

        return FileSetCompilation
            .Create(
                [
                    syntaxTree
                ])
            .GetSemanticModel(
                syntaxTree)
            .GetDeclaredSymbol(
                syntaxTree
                    .GetRoot()
                    .DescendantNodes()
                    .OfType<MethodDeclarationSyntax>()
                    .Single())!;
    }

    [Theory]
    [InlineData(
        new int[] { },
        new[]
        {
            0
        })]
    [InlineData(
        new[]
        {
            0,
            1,
        },
        new[]
        {
            0,
            1,
            2,
        })]
    [InlineData(
        new[]
        {
            1,
            0,
        },
        new[]
        {
            0,
            2,
            1,
        })]
    public void ReceiverFirst_Keeps_The_Receiver_Ahead_Of_The_Moved_Parameters(
        int[] permutation,
        int[] expected)
        => Assert
            .Equal(
                expected,
                ExtensionImplementation
                    .ReceiverFirst(
                        permutation));
}
