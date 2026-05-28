using Csf.Layout.Rewriters.Semantic;
using Csf.Workspace;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace Csf.Layout.Tests.Rewriters;

public sealed class BoolPrefixRewriterTests
{
    [Fact]
    public void Adds_Is_Prefix_To_NonPublic_Bool_Field()
    {
        const string source
            = """
            class C
            {
                private bool _ready;
                bool F() { return _ready; }
            }
            """;

        var output
            = Rewrite(
                source);

        Assert.Contains(
            "_isReady",
            output);

        Assert.Contains(
            "return _isReady;",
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

        return new BoolPrefixRewriter(
            semanticModel)
            .Visit(
                syntaxTree
                    .GetRoot())!
            .ToFullString();
    }

    [Fact]
    public void Adds_Is_Prefix_To_NonPublic_Bool_Method()
    {
        const string source
            = """
            class C
            {
                private bool Ready() => true;
                bool F() { return Ready(); }
            }
            """;

        var output
            = Rewrite(
                source);

        Assert.Contains(
            "bool IsReady()",
            output);

        Assert.Contains(
            "return IsReady();",
            output);
    }

    [Fact]
    public void Adds_Is_Prefix_To_NonPublic_Bool_Property()
    {
        const string source
            = """
            class C
            {
                private bool Valid { get; set; }
                bool F() { return Valid; }
            }
            """;

        var output
            = Rewrite(
                source);

        Assert.Contains(
            "bool IsValid",
            output);

        Assert.Contains(
            "return IsValid;",
            output);
    }

    [Fact]
    public void Does_Not_Rename_Bool_Field_Referenced_In_Disabled_Branch()
    {
        // A reference inside an inactive #if is DisabledTextTrivia — invisible to the
        // per-file rewriter. Renaming the field updates the active references but not the
        // hidden one, breaking the build under the symbol set that activates that branch
        // (Serilog SecondaryLoggerSink, CS0103). Leave the field alone.
        const string source
            = """
            class C
            {
                private bool _ready;
                bool F() { return _ready; }
            #if FEATURE
                bool G() { return _ready; }
            #endif
            }
            """;

        var output
            = Rewrite(
                source);

        Assert.Contains(
            "_ready",
            output);

        Assert.DoesNotContain(
            "_isReady",
            output);
    }

    [Fact]
    public void Leaves_Internal_Bool_Member_Unchanged()
    {
        // An internal member can be referenced from another file in the same assembly;
        // the per-file rename would leave those callers dangling (CS1061). Warn, not rename.
        const string source
            = """
            class C
            {
                internal bool Valid { get; set; }
            }
            """;

        var output
            = Rewrite(
                source);

        Assert.Contains(
            "internal bool Valid",
            output);

        Assert.DoesNotContain(
            "IsValid",
            output);
    }

    [Fact]
    public void Leaves_Member_Already_Prefixed_Alone()
    {
        const string source
            = """
            class C
            {
                private bool HasName { get; set; }
                private bool CanRun() => true;
                private bool ShouldStop { get; set; }
            }
            """;

        var output
            = Rewrite(
                source);

        Assert.Contains(
            "bool HasName",
            output);

        Assert.Contains(
            "bool CanRun()",
            output);

        Assert.Contains(
            "bool ShouldStop",
            output);

        Assert.DoesNotContain(
            "IsHasName",
            output);
    }

    [Fact]
    public void Leaves_NonBool_Member_Alone()
    {
        const string source
            = """
            class C
            {
                private int Count { get; set; }
            }
            """;

        var output
            = Rewrite(
                source);

        Assert.Contains(
            "int Count",
            output);

        Assert.DoesNotContain(
            "IsCount",
            output);
    }

    [Fact]
    public void Leaves_Public_Bool_Member_Unchanged()
    {
        const string source
            = """
            class C
            {
                public bool Valid { get; set; }
            }
            """;

        var output
            = Rewrite(
                source);

        Assert.Contains(
            "bool Valid",
            output);

        Assert.DoesNotContain(
            "IsValid",
            output);
    }

    [Fact]
    public void Renames_Generic_Bool_Method_Explicit_Type_Argument_Call_Site()
    {
        // A parameterless generic bool method can only be called with explicit type
        // arguments — `Ready<int>()` — which is a GenericNameSyntax, not an
        // IdentifierNameSyntax. A rewriter that visits only identifier names renames
        // the declaration but leaves that call site dangling (CS0103).
        const string source
            = """
            class C
            {
                private bool Ready<T>() => true;
                bool F() { return Ready<int>(); }
            }
            """;

        var output
            = Rewrite(
                source);

        Assert.Contains(
            "bool IsReady<T>(",
            output);

        Assert.Contains(
            "return IsReady<int>();",
            output);
    }

    [Fact]
    public void Does_Not_Rename_The_Program_Entry_Point_Main()
    {
        // A static parameterless `bool Main()` is a valid program entry point; renaming it
        // to `IsMain` removes the entry point and breaks the build (CS5001). It must be left
        // alone despite returning bool and lacking an Is/Has/Can/Should prefix.
        const string source
            = """
            class Program
            {
                static bool Main()
                {
                    return true;
                }
            }
            """;

        var output
            = Rewrite(
                source);

        Assert.Contains(
            "Main()",
            output);

        Assert.DoesNotContain(
            "IsMain",
            output);
    }

    [Fact]
    public void Skips_Override_Bool_Property()
    {
        const string source
            = """
            class B { protected virtual bool Valid => true; }
            class C : B
            {
                protected override bool Valid => true;
            }
            """;

        var output
            = Rewrite(
                source);

        Assert.DoesNotContain(
            "IsValid",
            output);
    }
}
