using Xunit;

namespace Csf.Workspace.Tests;

/// <summary>
/// The compiler calls some methods from syntax that names no method, passing the arguments
/// in the order the language fixes: there is no call site for the reorder to rewrite, so it
/// must leave these methods alone. Before 2026-12-14 each one below was reordered and the
/// program still compiled, but computed something else: `buf[1..4]` printed `40` instead of
/// `20,30,40`, the handler got its two counts swapped, the join paired different items.
/// </summary>
public sealed class LanguagePatternReorderTests
{
    [Fact]
    public void Leaves_A_Method_Whose_Parameter_An_Interpolated_String_Handler_Reads_From()
    {
        // C# requires each argument the handler reads to be written before the handler's own
        // (CS8950): with the handler's parameter first, the positional call no longer builds.
        const string source
            = """
            using System.Runtime.CompilerServices;

            [InterpolatedStringHandler]
            ref struct ZoneHandler
            {
                public ZoneHandler(int literalLength, int formattedCount, int zone) { }
                public void AppendLiteral(string text) { }
                public void AppendFormatted<T>(T value) { }
            }

            class Log
            {
                static int Write(int zone, [InterpolatedStringHandlerArgument("zone")] ZoneHandler message) => 0;
                int Run() => Write(7, $"at {2}");
            }
            """;

        Assert
            .Contains(
                """Write(int zone, [InterpolatedStringHandlerArgument("zone")] ZoneHandler message)""",
                Reordered(
                    source));
    }

    [Fact]
    public void Leaves_An_Indexer_Whose_Parameter_An_Interpolated_String_Handler_Reads_From()
    {
        const string source
            = """
            using System.Runtime.CompilerServices;

            [InterpolatedStringHandler]
            ref struct ZoneHandler
            {
                public ZoneHandler(int literalLength, int formattedCount, int zone) { }
                public void AppendLiteral(string text) { }
                public void AppendFormatted<T>(T value) { }
            }

            class Log
            {
                int this[int zone, [InterpolatedStringHandlerArgument("zone")] ZoneHandler message] => 0;
                int Run() => this[7, $"at {2}"];
            }
            """;

        Assert
            .Contains(
                """this[int zone, [InterpolatedStringHandlerArgument("zone")] ZoneHandler message]""",
                Reordered(
                    source));
    }

    [Fact]
    public void Leaves_Join_And_GroupBy_Which_A_Query_Calls()
    {
        const string source
            = """
            using System;

            class Bag
            {
            }

            static class BagQuery
            {
                public static int Join(this Bag outer, Bag inner, Func<int, int> outerKeySelector, Func<int, int> innerKeySelector, Func<int, int, int> resultSelector) => 0;
                public static int GroupBy(this Bag source, Func<int, int> keySelector, Func<int, int> elementSelector) => 0;
            }

            class Use
            {
                int Joined(Bag outer, Bag inner) => from o in outer join i in inner on o equals i + 1 select o + i;
                int Grouped(Bag bag) => from x in bag group x + 1 by x;
            }
            """;

        var output
            = Reordered(
                source);

        Assert
            .Contains(
                "Func<int, int> outerKeySelector, Func<int, int> innerKeySelector",
                output);

        Assert
            .Contains(
                "Func<int, int> keySelector, Func<int, int> elementSelector",
                output);
    }

    [Fact]
    public void Leaves_Slice_Which_A_Range_Calls()
    {
        const string source
            = """
            class Buf
            {
                public int Length => 5;
                public int this[int index] => index;
                public int Slice(int start, int length) => start * 10 + length;
            }

            class Use
            {
                int Range(Buf buf) => buf[1..4];
                bool List(Buf buf) => buf is [_, .. var rest, _] && rest == 13;
            }
            """;

        Assert
            .Contains(
                "Slice(int start, int length)",
                Reordered(
                    source));
    }

    [Fact]
    public void Leaves_The_Await_Hooks_Of_An_Async_Method_Builder()
    {
        const string source
            = """
            using System;
            using System.Runtime.CompilerServices;

            [AsyncMethodBuilder(typeof(JobBuilder))]
            class Job
            {
                public JobAwaiter GetAwaiter() => new();
            }

            class JobAwaiter : INotifyCompletion
            {
                public bool IsCompleted => true;
                public void GetResult() { }
                public void OnCompleted(Action continuation) { }
            }

            class JobBuilder
            {
                public static JobBuilder Create() => new();
                public Job Task => new();
                public void Start<TStateMachine>(ref TStateMachine stateMachine) where TStateMachine : IAsyncStateMachine => stateMachine.MoveNext();
                public void SetStateMachine(IAsyncStateMachine stateMachine) { }
                public void SetResult() { }
                public void SetException(Exception exception) { }
                public void AwaitOnCompleted<TAwaiter, TStateMachine>(ref TAwaiter waiter, ref TStateMachine machine) where TAwaiter : INotifyCompletion where TStateMachine : IAsyncStateMachine { }
                public void AwaitUnsafeOnCompleted<TAwaiter, TStateMachine>(ref TAwaiter waiter, ref TStateMachine machine) where TAwaiter : ICriticalNotifyCompletion where TStateMachine : IAsyncStateMachine { }
            }

            class Use
            {
                async Job Run()
                {
                    await new Job();
                }
            }
            """;

        var output
            = Reordered(
                source);

        Assert
            .Contains(
                "AwaitOnCompleted<TAwaiter, TStateMachine>(ref TAwaiter waiter, ref TStateMachine machine)",
                output);

        Assert
            .Contains(
                "AwaitUnsafeOnCompleted<TAwaiter, TStateMachine>(ref TAwaiter waiter, ref TStateMachine machine)",
                output);
    }

    [Fact]
    public void Leaves_The_Family_Of_An_Interface_Method_Whose_Parameter_A_Handler_Reads_From()
    {
        // A call through the interface binds the interface method's parameters, so its mark
        // keeps the implementation's order too.
        const string source
            = """
            using System.Runtime.CompilerServices;

            [InterpolatedStringHandler]
            ref struct ZoneHandler
            {
                public ZoneHandler(int literalLength, int formattedCount, int zone) { }
                public void AppendLiteral(string text) { }
                public void AppendFormatted<T>(T value) { }
            }

            interface ILog
            {
                int Write(int zone, [InterpolatedStringHandlerArgument("zone")] ZoneHandler message);
            }

            class Log : ILog
            {
                public int Write(int zone, ZoneHandler message) => 0;
                static int Run(ILog log) => log.Write(7, $"at {2}");
            }
            """;

        var output
            = Reordered(
                source);

        Assert
            .Contains(
                """int Write(int zone, [InterpolatedStringHandlerArgument("zone")] ZoneHandler message);""",
                output);

        Assert
            .Contains(
                "public int Write(int zone, ZoneHandler message)",
                output);
    }

    [Fact]
    public void Leaves_The_Members_Of_An_Interpolated_String_Handler()
    {
        const string source
            = """
            using System.Runtime.CompilerServices;

            [InterpolatedStringHandler]
            ref struct Handler
            {
                public Handler(int literalLength, int formattedCount) { }
                public void AppendLiteral(string text) { }
                public void AppendFormatted<T>(T value, int alignment, string format) { }
            }

            class Use
            {
                static int Take(Handler handler) => 0;
                int Run() => Take($"ab{1,3:x}");
            }
            """;

        var output
            = Reordered(
                source);

        Assert
            .Contains(
                "Handler(int literalLength, int formattedCount)",
                output);

        Assert
            .Contains(
                "AppendFormatted<T>(T value, int alignment, string format)",
                output);
    }

    [Fact]
    public void Still_Reorders_An_Ordinary_Method_Beside_Them()
    {
        // Control: the same harness reorders a method nothing calls by pattern.
        const string source
            = """
            class Buf
            {
                public int Cut(int start, int length) => start * 10 + length;
                int Use() => Cut(1, 3);
            }
            """;

        Assert
            .Contains(
                "Cut(int length, int start)",
                Reordered(
                    source));
    }

    private static string Reordered(
        string source)
        => WholeSetParameterReorder
            .Run(
                [
                    new WholeSetParameterReorder.FileText(
                        "a.cs",
                        source)
                ])[0]
            .Source;
}
