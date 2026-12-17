using Csf.Layout.Rewriters.Semantic;
using Csf.Workspace;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Csf.Layout.Tests.Rewriters;

public sealed class NewspaperOrderRewriterTests
{
    [Fact]
    public void Emits_A_Type_Qualified_Private_Static_Callee_Under_Its_Caller()
    {
        // Helper is `private static`, conventionally called type-qualified —
        // C.Helper(). It is still a private sibling helper, so it must trail its
        // caller A. Zed reaches no helper. Without detecting the type-qualified
        // call the helper would be dropped from the call graph and emitted as an
        // alphabetical orphan after Zed — a different member order.
        const string source
            = """
            class C
            {
                public void Zed() { }
                public void A() { C.Helper(); }
                private static void Helper() { }
            }
            """;

        Assert
            .Equal(
                [
                    "A",
                    "Helper",
                    "Zed"
                ],
                MethodOrder(
                    Rewrite(
                        source)));
    }

    [Fact]
    public void Emits_An_Extension_Helper_Called_On_Its_Receiver_Under_Its_Caller()
    {
        // Helper is a private extension method called as `s.Helper()`. The call binds to
        // the reduced form of the method, a symbol of its own, so the declaration went
        // unmatched and Helper dropped to an orphan after Other; called as `Helper(s)` it
        // trailed Run (audit L6).
        const string source
            = """
            static class C
            {
                public static int Run(string s) { return s.Helper() + Other(s); }
                private static int Helper(this string s) { return s.Length; }
                private static int Other(string s) { return s.Length; }
            }
            """;

        Assert
            .Equal(
                [
                    "Run",
                    "Helper",
                    "Other"
                ],
                MethodOrder(
                    Rewrite(
                        source)));
    }

    [Fact]
    public void Emits_Private_Callees_In_First_Use_Order()
    {
        // A's body calls Second before First — the helpers trail A in that
        // first-use order, not alphabetically.
        const string source
            = """
            class C
            {
                public void A() { Second(); First(); }
                private void First() { }
                private void Second() { }
            }
            """;

        Assert
            .Equal(
                [
                    "A",
                    "Second",
                    "First"
                ],
                MethodOrder(
                    Rewrite(
                        source)));
    }

    // Ping and Pong use each other and nothing reaches them: no method is dropped, they
    // close the methods alphabetically.
    [Fact]
    public void Keeps_A_Cycle_No_Method_Reaches_At_The_End()
    {
        const string source
            = """
            class C
            {
                private void Pong() { Ping(); }
                public void Zed() { }
                private void Ping() { Pong(); }
            }
            """;

        Assert
            .Equal(
                [
                    "Zed",
                    "Ping",
                    "Pong"
                ],
                MethodOrder(
                    Rewrite(
                        source)));
    }

    // Only exposed callers place a helper (spec § 7): Format stays under Run although
    // the orphan Unused, at the end, uses it too.
    [Fact]
    public void Keeps_A_Helper_Under_Its_Exposed_Caller_Though_An_Orphan_Uses_It()
    {
        const string source
            = """
            class C
            {
                public void Run() { Format(); }
                public void Zed() { }
                private void Format() { }
                private void Unused() { Format(); }
            }
            """;

        Assert
            .Equal(
                [
                    "Run",
                    "Format",
                    "Zed",
                    "Unused"
                ],
                MethodOrder(
                    Rewrite(
                        source)));
    }

    // An argument whose type does not resolve leaves the call to an overloaded helper unbound:
    // the compilation cannot say which Log Abc uses, so both keep their slots and the other
    // methods order around them. Counting both as used would put them under Abc, after Zed.
    [Fact]
    public void Keeps_A_Helper_Where_It_Is_When_A_Call_To_It_Cannot_Be_Bound()
    {
        const string source
            = """
            class C
            {
                private void Log(int x) { }
                private void Log(string x) { }
                public void Zed() { }
                public void Abc(Unresolvable u) { Log(u.Value); }
            }
            """;

        Assert
            .Equal(
                [
                    "Log",
                    "Log",
                    "Abc",
                    "Zed"
                ],
                MethodOrder(
                    Rewrite(
                        source)));
    }

    // Walk calls itself and Check: calling itself does not make it used by another, so it
    // stays an orphan, emitted once, with Check after it.
    [Fact]
    public void Keeps_A_Recursive_Orphan_Once_With_Its_Helper_After_It()
    {
        const string source
            = """
            class C
            {
                public C() { Walk(3); }
                private bool Check(int n) => n > 0;
                private void Walk(int n) { if (Check(n)) Walk(n - 1); }
            }
            """;

        Assert
            .Equal(
                [
                    "Walk",
                    "Check"
                ],
                MethodOrder(
                    Rewrite(
                        source)));
    }

    // A helper only a kept helper reaches is kept too: ordering Inner by its reachers would
    // depend on which of the two Logs the project binds the call to.
    [Fact]
    public void Keeps_The_Helpers_A_Kept_Helper_Reaches()
    {
        const string source
            = """
            class C
            {
                private void Inner() { }
                private void Log(int x) { Inner(); }
                private void Log(string x) { }
                public void Zed() { }
                public void Abc(Unresolvable u) { Log(u.Value); }
            }
            """;

        Assert
            .Equal(
                [
                    "Inner",
                    "Log",
                    "Log",
                    "Abc",
                    "Zed"
                ],
                MethodOrder(
                    Rewrite(
                        source)));
    }

    [Fact]
    public void Leaves_A_Cross_Referencing_Initializer_Type_Untouched()
    {
        // A field initializer references a sibling — the syntactic
        // MemberReorderRewriter skips this type, and so must the newspaper pass.
        const string source
            = """
            class C
            {
                private int _seed = Compute();
                public void A() { Helper(); }
                public void B() { }
                private void Helper() { }
                private static int Compute() => 1;
            }
            """;

        Assert
            .Equal(
                [
                    "A",
                    "B",
                    "Helper",
                    "Compute"
                ],
                MethodOrder(
                    Rewrite(
                        source)));
    }

    // nameof names a method without using it: the helper stays with the orphans.
    [Fact]
    public void Leaves_A_Helper_Named_Only_In_Nameof_With_The_Orphans()
    {
        const string source
            = """
            class C
            {
                public void Zed() { }
                private void Helper() { }
                public string Abc() => nameof(Helper);
            }
            """;

        Assert
            .Equal(
                [
                    "Abc",
                    "Zed",
                    "Helper"
                ],
                MethodOrder(
                    Rewrite(
                        source)));
    }

    // With Node declared in the file, as a project load sees it, each WithInner call binds to
    // one overload and the helpers follow Normalize in first-use order. A lone file binds
    // against the base class library alone, where Node is unknown, node.Group has no type and
    // both WithInner are candidates at both calls; counting each call as a use of both once
    // moved Fix below the second WithInner, so a file formatted with the project loaded failed
    // the lone-file check. The lone-file pass must leave the project's order alone.
    [Fact]
    public void Leaves_The_Project_Order_Alone_When_The_Overloads_Cannot_Be_Told_Apart()
    {
        const string declaredTypes
            = """
            class Group { }
            class Indent { }
            class Node { public Group Group; public Indent Indent; }

            """;

        const string type
            = """
            static class C
            {
                private static void WithInner(Indent indent, object inner) { }
                private static void Fix(object inner) { }
                private static void WithInner(Group group, object inner) { }
                public static void Normalize(Node node) { WithInner(node.Group, node); Fix(node); WithInner(node.Indent, node); }
            }
            """;

        var orderedWithTheProject
            = Rewrite(
                $"{declaredTypes}{type}");

        Assert
            .Equal(
                [
                    "Normalize",
                    "WithInner",
                    "Fix",
                    "WithInner"
                ],
                MethodOrder(
                    orderedWithTheProject));

        var orderedWithTheProjectAlone
            = orderedWithTheProject
                .Replace(
                    declaredTypes,
                    string.Empty);

        Assert
            .Equal(
                orderedWithTheProjectAlone,
                Rewrite(
                    orderedWithTheProjectAlone));
    }

    // The order is the same whether the interface a method implements resolves or not:
    // it used to differ with the references at hand (the runtime csf ran on, a loaded
    // project), so one file could be ordered two ways.
    [Theory]
    [InlineData("System.IDisposable")]
    [InlineData("IUnresolvableDisposable")]
    public void Orders_An_Interface_Method_The_Same_Whether_Or_Not_The_Interface_Resolves(
        string interfaceName)
    {
        var source
            = $$"""
            class C : {{interfaceName}}
            {
                public void Zed() { }
                private void Release() { }
                public void Dispose() => Release();
                public void Abc() { }
            }
            """;

        Assert
            .Equal(
                [
                    "Abc",
                    "Dispose",
                    "Release",
                    "Zed"
                ],
                MethodOrder(
                    Rewrite(
                        source)));
    }

    // ToString overrides System.Object.ToString, whose family lives in metadata: it orders
    // like any other exposed method, its helper after it.
    [Fact]
    public void Orders_An_Override_Like_Any_Method_With_Its_Helper_After_It()
    {
        const string source
            = """
            class C
            {
                public void Zed() { }
                private string Describe() => "c";
                public override string ToString() => Describe();
                public void Abc() { }
            }
            """;

        Assert
            .Equal(
                [
                    "Abc",
                    "ToString",
                    "Describe",
                    "Zed"
                ],
                MethodOrder(
                    Rewrite(
                        source)));
    }

    // Ca and Cb form a cycle that calls into the cycle of Aping and Bpong: only the first
    // reaches the second, so it comes first although Aping sorts before it.
    [Fact]
    public void Places_A_Cycle_Another_Cycle_Calls_After_It()
    {
        const string source
            = """
            class C
            {
                private void Aping() { Bpong(); }
                private void Bpong() { Aping(); }
                private void Ca() { Cb(); Aping(); }
                private void Cb() { Ca(); }
            }
            """;

        Assert
            .Equal(
                [
                    "Ca",
                    "Cb",
                    "Aping",
                    "Bpong"
                ],
                MethodOrder(
                    Rewrite(
                        source)));
    }

    // Ping and Pong call each other and nothing else reaches them: Ping, the first, is the
    // orphan, followed in first-use order by Aid, which it uses, and by Pong, although Aid
    // sorts first.
    [Fact]
    public void Places_A_Cycles_Helper_After_The_Member_That_Uses_It()
    {
        const string source
            = """
            class C
            {
                public void Zed() { }
                private void Pong() { Ping(); }
                private void Ping() { Aid(); Pong(); }
                private void Aid() { }
            }
            """;

        Assert
            .Equal(
                [
                    "Zed",
                    "Ping",
                    "Aid",
                    "Pong"
                ],
                MethodOrder(
                    Rewrite(
                        source)));
    }

    // A generic helper is used whatever type arguments the use gives it, written or inferred.
    [Theory]
    [InlineData("First<int>(xs)")]
    [InlineData("First(xs)")]
    public void Places_A_Generic_Helper_After_The_Method_That_Uses_It(
        string use)
    {
        var source
            = $$"""
            class C
            {
                public void Zed() { }
                private T First<T>(T[] items) => items[0];
                public int Abc(int[] xs) => {{use}};
            }
            """;

        Assert
            .Equal(
                [
                    "Abc",
                    "First",
                    "Zed"
                ],
                MethodOrder(
                    Rewrite(
                        source)));
    }

    // Ping and Pong call each other and both use Aid: neither waits for the other, and Aid
    // follows them both, under Run, before Zed.
    [Fact]
    public void Places_A_Helper_A_Cycle_Shares_After_The_Cycle()
    {
        const string source
            = """
            class C
            {
                public void Run() { Ping(); }
                public void Zed() { }
                private void Aid() { }
                private void Ping() { Pong(); Aid(); }
                private void Pong() { Ping(); Aid(); }
            }
            """;

        Assert
            .Equal(
                [
                    "Run",
                    "Ping",
                    "Pong",
                    "Aid",
                    "Zed"
                ],
                MethodOrder(
                    Rewrite(
                        source)));
    }

    // Check uses Format before Load does: Format still follows Load, which uses it too.
    [Fact]
    public void Places_A_Helper_A_Method_And_Its_Own_Helper_Share_After_The_Latter()
    {
        const string source
            = """
            class C
            {
                public void Run() { Check(); }
                private void Format() { }
                private void Check() { Format(); Load(); }
                private void Load() { Format(); }
            }
            """;

        Assert
            .Equal(
                [
                    "Run",
                    "Check",
                    "Load",
                    "Format"
                ],
                MethodOrder(
                    Rewrite(
                        source)));
    }

    // A calls Shared, B reaches it through Helper: both go under B, Helper before the Shared
    // it calls.
    [Fact]
    public void Places_A_Helper_Chain_Under_The_Last_Method_That_Reaches_It()
    {
        const string source
            = """
            class C
            {
                private void Shared() { }
                public void A() { Shared(); }
                private void Helper() { Shared(); }
                public void B() { Helper(); }
            }
            """;

        Assert
            .Equal(
                [
                    "A",
                    "B",
                    "Helper",
                    "Shared"
                ],
                MethodOrder(
                    Rewrite(
                        source)));
    }

    // A helper passed as a method group is used by the method that passes it, whether the
    // call it is passed to resolves or not, and however it is named.
    [Theory]
    [InlineData("System.Array.Exists(xs, IsEven)")]
    [InlineData("Unresolvable.Exists(xs, IsEven)")]
    [InlineData("System.Array.Exists(xs, this.IsEven)")]
    public void Places_A_Helper_Passed_As_A_Method_Group_After_The_Method_That_Passes_It(
        string use)
    {
        var source
            = $$"""
            class C
            {
                public void Zed() { }
                private bool IsEven(int x) => x % 2 == 0;
                public bool Abc(int[] xs) => {{use}};
            }
            """;

        Assert
            .Equal(
                [
                    "Abc",
                    "IsEven",
                    "Zed"
                ],
                MethodOrder(
                    Rewrite(
                        source)));
    }

    // A reaches Shared through First, B calls it: Shared goes under B, the last to reach it,
    // below First and below B; First, reached by A alone, stays under A.
    [Fact]
    public void Places_A_Helper_Reached_Through_Another_Under_The_Last_Method_That_Reaches_It()
    {
        const string source
            = """
            class C
            {
                public void B() { Shared(); }
                public void A() { First(); }
                private void Shared() { }
                private void First() { Shared(); }
            }
            """;

        Assert
            .Equal(
                [
                    "A",
                    "First",
                    "B",
                    "Shared"
                ],
                MethodOrder(
                    Rewrite(
                        source)));
    }

    // First and Second both use Shared: it waits for Second, the last of them, rather
    // than sitting under First above Second.
    [Fact]
    public void Places_A_Helper_Two_Helpers_Share_After_The_Last_Of_Them()
    {
        const string source
            = """
            class C
            {
                public void Run() { First(); Second(); }
                private void Shared() { }
                private void First() { Shared(); }
                private void Second() { Shared(); }
            }
            """;

        Assert
            .Equal(
                [
                    "Run",
                    "First",
                    "Second",
                    "Shared"
                ],
                MethodOrder(
                    Rewrite(
                        source)));
    }

    // Two orphans share Shared: it goes after the last of them, as with entry points.
    [Fact]
    public void Places_A_Helper_Two_Orphans_Share_After_The_Last_Of_Them()
    {
        const string source
            = """
            class C
            {
                public C() { Build(); Apply(); }
                private void Shared() { }
                private void Build() { Shared(); }
                private void Apply() { Shared(); }
            }
            """;

        Assert
            .Equal(
                [
                    "Apply",
                    "Build",
                    "Shared"
                ],
                MethodOrder(
                    Rewrite(
                        source)));
    }

    // Helper is called by both A and B: it goes after the last of them, so both sit above it
    // (spec § 7: "after the lexically last exposed caller").
    [Fact]
    public void Places_A_Shared_Helper_After_The_Last_Method_That_Uses_It()
    {
        const string source
            = """
            class C
            {
                public void A() { Helper(); }
                public void B() { Helper(); }
                private void Helper() { }
            }
            """;

        Assert
            .Equal(
                [
                    "A",
                    "B",
                    "Helper"
                ],
                MethodOrder(
                    Rewrite(
                        source)));
    }

    [Fact]
    public void Places_A_Union_Helper_Immediately_After_Its_Caller()
    {
        const string source
            = """
            union Pet(int, string)
            {
                public int A() => Helper();
                public int B() => 0;
                private int Helper() => 1;
            }
            """;

        Assert
            .Equal(
                [
                    "A",
                    "Helper",
                    "B"
                ],
                MethodOrder(
                    Rewrite(
                        source)));
    }

    [Fact]
    public void Places_An_Event_Handler_After_The_Method_That_Subscribes_It()
    {
        const string source
            = """
            class C
            {
                public event System.Action? Ticked;
                public void Zed() { }
                private void OnTicked() { }
                public void Abc() { Ticked += OnTicked; }
            }
            """;

        Assert
            .Equal(
                [
                    "Abc",
                    "OnTicked",
                    "Zed"
                ],
                MethodOrder(
                    Rewrite(
                        source)));
    }

    [Fact]
    public void Places_An_Extension_Block_Helper_Immediately_After_Its_Caller()
    {
        const string source
            = """
            static class E
            {
                extension(int[] source)
                {
                    public int A() => source.Helper();
                    public int B() => 0;
                    private int Helper() => source.Length;
                }
            }
            """;

        Assert
            .Equal(
                [
                    "A",
                    "Helper",
                    "B"
                ],
                MethodOrder(
                    Rewrite(
                        source)));
    }

    // Rules is used only by the constructor, so it is an orphan; Check, which Rules uses,
    // follows it although it sorts first.
    [Fact]
    public void Places_An_Orphans_Helper_After_It()
    {
        const string source
            = """
            class C
            {
                public C() { Rules(); }
                public void Zed() { }
                private bool Check() => true;
                private void Rules() { Check(); }
            }
            """;

        Assert
            .Equal(
                [
                    "Zed",
                    "Rules",
                    "Check"
                ],
                MethodOrder(
                    Rewrite(
                        source)));
    }

    [Fact]
    public void Places_Orphan_Private_Helpers_Alphabetical_At_The_End()
    {
        const string source
            = """
            class C
            {
                public void A() { }
                private void Zeta() { }
                private void Alpha() { }
            }
            """;

        Assert
            .Equal(
                [
                    "A",
                    "Alpha",
                    "Zeta"
                ],
                MethodOrder(
                    Rewrite(
                        source)));
    }

    [Fact]
    public void Places_Single_Caller_Helper_Immediately_After_Its_Caller()
    {
        // Helper is private and called only by A — newspaper rule puts it
        // right after A, ahead of the exposed method B.
        const string source
            = """
            class C
            {
                public void A() { Helper(); }
                public void B() { }
                private void Helper() { }
            }
            """;

        Assert
            .Equal(
                [
                    "A",
                    "Helper",
                    "B"
                ],
                MethodOrder(
                    Rewrite(
                        source)));
    }

    [Fact]
    public void Recursively_Places_A_Helpers_Own_Helper_After_It()
    {
        const string source
            = """
            class C
            {
                public void A() { First(); }
                public void B() { }
                private void First() { Second(); }
                private void Second() { }
            }
            """;

        Assert
            .Equal(
                [
                    "A",
                    "First",
                    "Second",
                    "B"
                ],
                MethodOrder(
                    Rewrite(
                        source)));
    }

    [Fact]
    public void Reorders_A_Family_Method_When_The_Whole_Family_Is_In_Source()
    {
        // IFoo and its implementer C are both in the file — the family is fully
        // owned, so Bar participates in the newspaper ordering like any method.
        const string source
            = """
            interface IFoo { void Bar(); }
            class C : IFoo
            {
                public void Zed() { }
                public void Bar() { }
            }
            """;

        // Bar and Zed are both entry points; alphabetical => Bar before Zed.
        // (The leading "Bar" is the interface's own declaration.)
        Assert
            .Equal(
                [
                    "Bar",
                    "Bar",
                    "Zed"
                ],
                MethodOrder(
                    Rewrite(
                        source)));
    }

    [Fact]
    public void Walks_Entry_Points_In_Alphabetical_Order()
    {
        // Even when the input order is Zed-then-Abc, the newspaper walk visits
        // the entry points alphabetically; a helper used only by Abc trails Abc.
        const string source
            = """
            class C
            {
                public void Zed() { }
                public void Abc() { Helper(); }
                private void Helper() { }
            }
            """;

        Assert
            .Equal(
                [
                    "Abc",
                    "Helper",
                    "Zed"
                ],
                MethodOrder(
                    Rewrite(
                        source)));
    }

    private static string[] MethodOrder(
        string output)
    {
        var syntaxTree
            = CSharpSyntaxTree
                .ParseText(
                    output);

        return syntaxTree
            .GetRoot()
            .DescendantNodes()
            .OfType<MethodDeclarationSyntax>()
            .Select(
                method =>
                    method
                        .Identifier
                        .ValueText)
            .ToArray();
    }

    private static string Rewrite(
        string source)
    {
        var syntaxTree
            = CSharpSyntaxTree
                .ParseText(
                    source);

        var semanticModel
            = SemanticModelProvider
                .ForSingleTree(
                    syntaxTree);

        return new NewspaperOrderRewriter(
            semanticModel)
            .Visit(
                syntaxTree.GetRoot())
            .ToFullString();
    }
}
