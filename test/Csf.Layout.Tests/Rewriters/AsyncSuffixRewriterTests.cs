using Csf.Layout.Rewriters.Semantic;
using Csf.Workspace;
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
}
