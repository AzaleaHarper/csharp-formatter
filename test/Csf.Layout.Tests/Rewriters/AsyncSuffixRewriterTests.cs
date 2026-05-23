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
