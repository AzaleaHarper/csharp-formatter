using System.Collections.Generic;
using System.Linq;
using Csf.Layout.Rewriters.Semantic;
using Csf.Workspace;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace Csf.Layout.Tests.Rewriters;

public sealed class AsyncSuffixRewriterTests
{
    [Fact]
    public void Adds_Async_Suffix_To_NonPublic_Task_Method()
    {
        const string source
            = """
            using System.Threading.Tasks;
            class C
            {
                private Task Load() => Task.CompletedTask;
                void F() { Load(); }
            }
            """;

        var output
            = Rewrite(
                source);

        Assert.Contains(
            "Task LoadAsync()",
            output);

        Assert.Contains(
            "LoadAsync();",
            output);
    }

    private static string Rewrite(
        string source)
    {
        var syntaxTree
            = CSharpSyntaxTree.ParseText(
                source);

        var semanticModel
            = SemanticModelProvider.ForSingleTree(
                syntaxTree);

        return new AsyncSuffixRewriter(
            semanticModel)
            .Visit(
                syntaxTree
                    .GetRoot())!
            .ToFullString();
    }

    [Fact]
    public void Does_Not_Rename_Main_Via_Semantic_Entry_Point_Check()
    {
        // Both the semantic check (Compilation.GetEntryPoint) and the syntactic fallback (static Main)
        // agree on a static async Task<int> Main; this test pins that the semantic path — built here
        // against an OutputKind.ConsoleApplication compilation so GetEntryPoint returns the real Main
        // symbol — agrees with the rename guard. It confirms the semantic branch concurs with the
        // skip, not that it's the sole decider (the syntactic check would also fire here).
        const string source
            = """
            using System.Threading.Tasks;
            class Program
            {
                static async Task<int> Main(string[] args)
                {
                    await Task.Yield();
                    return 0;
                }
            }
            """;

        var output
            = RewriteAsConsoleApp(
                source);

        Assert.Contains(
            "Main(",
            output);

        Assert.DoesNotContain(
            "MainAsync",
            output);
    }

    private static string RewriteAsConsoleApp(
        string source)
    {
        var syntaxTree
            = CSharpSyntaxTree.ParseText(
                source);

        IEnumerable<MetadataReference> references
            = AppContext.GetData(
                "TRUSTED_PLATFORM_ASSEMBLIES") is string tpa
                ? tpa
                    .Split(
                        System
                            .IO
                            .Path
                            .PathSeparator)
                    .Where(p => !string.IsNullOrEmpty(p))
                    .Select(p => MetadataReference.CreateFromFile(p))
                    .Cast<MetadataReference>()
                    .ToArray()
                : [
                    MetadataReference.CreateFromFile(
                        typeof(object)
                            .Assembly
                            .Location)
                ];

        var cSharpCompilation
            = CSharpCompilation.Create(
                "ExeAsm",
                [
                    syntaxTree
                ],
                references,
                new CSharpCompilationOptions(
                    OutputKind.ConsoleApplication));

        return new AsyncSuffixRewriter(
            cSharpCompilation
                .GetSemanticModel(
                    syntaxTree))
            .Visit(
                syntaxTree
                    .GetRoot())!
            .ToFullString();
    }

    [Fact]
    public void Does_Not_Rename_The_Program_Entry_Point_Main()
    {
        // A static async `Task Main` is the program entry point; renaming it to `MainAsync`
        // removes the entry point (CS5001). It must be left alone despite returning Task.
        const string source
            = """
            using System.Threading.Tasks;
            class Program
            {
                static async Task<int> Main(string[] args)
                {
                    await Task.Yield();
                    return 0;
                }
            }
            """;

        var output
            = Rewrite(
                source);

        Assert.Contains(
            "Main(",
            output);

        Assert.DoesNotContain(
            "MainAsync",
            output);
    }

    [Fact]
    public void Handles_ValueTask_Returning_Method()
    {
        const string source
            = """
            using System.Threading.Tasks;
            class C
            {
                private ValueTask Save() => ValueTask.CompletedTask;
            }
            """;

        var output
            = Rewrite(
                source);

        Assert.Contains(
            "SaveAsync()",
            output);
    }

    [Fact]
    public void Leaves_Method_That_Already_Ends_In_Async_Alone()
    {
        const string source
            = """
            using System.Threading.Tasks;
            class C
            {
                private Task LoadAsync() => Task.CompletedTask;
            }
            """;

        var output
            = Rewrite(
                source);

        Assert.Contains(
            "Task LoadAsync()",
            output);

        Assert.DoesNotContain(
            "LoadAsyncAsync",
            output);
    }

    [Fact]
    public void Leaves_NonTask_Method_Alone()
    {
        const string source
            = """
            class C
            {
                private int Load() => 1;
            }
            """;

        var output
            = Rewrite(
                source);

        Assert.Contains(
            "int Load()",
            output);

        Assert.DoesNotContain(
            "LoadAsync",
            output);
    }

    [Fact]
    public void Leaves_Public_Task_Method_Unchanged()
    {
        const string source
            = """
            using System.Threading.Tasks;
            class C
            {
                public Task Load() => Task.CompletedTask;
            }
            """;

        var output
            = Rewrite(
                source);

        Assert.Contains(
            "Task Load()",
            output);

        Assert.DoesNotContain(
            "LoadAsync",
            output);
    }

    [Fact]
    public void Renames_Call_Site_Even_When_Overload_Resolution_Fails()
    {
        // When a call's surrounding context does not fully bind, csf's per-file
        // compilation can leave its Symbol null with the method in CandidateSymbols
        // (OverloadResolutionFailure). The rename must still fire off the candidate,
        // or the declaration renames while the call dangles (CS0103) — the shape of
        // MediatR's NextWrapper inside nested lambdas. A deliberately arg-less call
        // forces the failure here while keeping the method as the sole candidate.
        const string source
            = """
            using System.Threading.Tasks;
            class C
            {
                private Task<int> Wrap(int value) => Task.FromResult(value);
                void F() { Wrap(); }
            }
            """;

        var output
            = Rewrite(
                source);

        Assert.Contains(
            "Task<int> WrapAsync(",
            output);

        Assert.Contains(
            "WrapAsync();",
            output);
    }

    [Fact]
    public void Renames_Explicit_Type_Argument_Call_Site()
    {
        // A generic method called with explicit type arguments — `Wrap<int>(1)` — is a
        // generic name, not an identifier name (the inferred form `Wrap(1)` is an
        // identifier name). Visiting only identifier names renames the declaration but
        // leaves the explicit-type-argument call site dangling (CS0103).
        const string source
            = """
            using System.Threading.Tasks;
            class C
            {
                private Task<T> Wrap<T>(T value) => Task.FromResult(value);
                void F() { Wrap<int>(1); }
            }
            """;

        var output
            = Rewrite(
                source);

        Assert.Contains(
            "Task<T> WrapAsync<T>(",
            output);

        Assert.Contains(
            "WrapAsync<int>(1)",
            output);
    }

    [Fact]
    public void Renames_Extension_Method_Call_Site()
    {
        // A private generic awaitable EXTENSION method: the call `task.Combine(x)` resolves
        // to the REDUCED extension symbol, whose OriginalDefinition is the reduced form —
        // not the unreduced static declaration _renames is keyed by. Without unwrapping
        // ReducedFrom the declaration renames while the extension call dangles (CS1061) —
        // MoreLINQ Merge.cs's `task.And(enumerator)`.
        const string source
            = """
            using System.Threading.Tasks;
            static class C
            {
                private static async Task<T1> Combine<T1, T2>(this Task<T1> task, T2 second)
                    => await task;
                static async Task M(Task<int> task) => await task.Combine("x");
            }
            """;

        var output
            = Rewrite(
                source);

        Assert.Contains(
            "CombineAsync<T1, T2>(",
            output);

        Assert.Contains(
            "task.CombineAsync(",
            output);
    }

    [Fact]
    public void Renames_Generic_Task_Method_Call_Site_With_Declaration()
    {
        // A generic method's call site binds to a CONSTRUCTED method (T inferred),
        // which is not equal to the original definition under the default symbol
        // comparer. The rename must match the original definition, or the call site
        // is left dangling while the declaration is renamed (CS0103). Regression for
        // MediatR's private async generic NextWrapper<T>.
        const string source
            = """
            using System.Threading.Tasks;
            class C
            {
                private Task<T> Wrap<T>(T value) => Task.FromResult(value);
                void F() { Wrap(1); }
            }
            """;

        var output
            = Rewrite(
                source);

        Assert.Contains(
            "Task<T> WrapAsync<T>(",
            output);

        Assert.Contains(
            "WrapAsync(1);",
            output);
    }

    [Fact]
    public void Renames_ValueTask_Extension_Call_Site_Chained_Under_If_Directive()
    {
        // Faithful to MoreLINQ Merge.cs: a private generic ValueTask extension `And`,
        // the whole file under `#if`, and the call chained (not awaited) — `task.And(e)
        // .AsTask()`. The declaration renames; the reduced extension call must too.
        const string source
            = """
            #if !NO_ASYNC_STREAMS
            using System.Threading.Tasks;
            using System.Collections.Generic;
            static class C
            {
                static void M(List<Task<(bool, int)>> list, ValueTask<bool> task, int e)
                    => list.Add(task.And(e).AsTask());
                static async ValueTask<(T1, T2)> And<T1, T2>(this ValueTask<T1> task, T2 second)
                    => (await task.ConfigureAwait(false), second);
            }
            #endif
            """;

        var output
            = Rewrite(
                source);

        Assert.Contains(
            "AndAsync<T1, T2>(",
            output);

        Assert.Contains(
            "task.AndAsync(",
            output);
    }

    [Fact]
    public void Skips_Override_Method()
    {
        // An override's name is fixed by the base declaration — renaming it
        // would break the override relationship.
        const string source
            = """
            using System.Threading.Tasks;
            class B { protected virtual Task Load() => Task.CompletedTask; }
            class C : B
            {
                protected override Task Load() => Task.CompletedTask;
            }
            """;

        var output
            = Rewrite(
                source);

        Assert.DoesNotContain(
            "LoadAsync",
            output);
    }

    [Fact]
    public void Skips_Rename_When_A_Same_Named_Reference_Cannot_Be_Resolved()
    {
        // If csf's model cannot resolve a reference to a rename target — an incomplete
        // compilation leaves it unbound, as with MoreLINQ Merge.cs's `task.And(...)` —
        // renaming the declaration would orphan that call (CS1061). Leave the member
        // alone. Here `Missing.Wrap()` does not bind (Missing is undefined), standing in
        // for the unresolvable reference.
        const string source
            = """
            using System.Threading.Tasks;
            class C
            {
                private Task Wrap() => Task.CompletedTask;
                void M() => Missing.Wrap();
            }
            """;

        var output
            = Rewrite(
                source);

        Assert.Contains(
            "Task Wrap()",
            output);

        Assert.DoesNotContain(
            "WrapAsync",
            output);
    }
}
