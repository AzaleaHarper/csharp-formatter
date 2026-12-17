using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace Csf.Workspace.Tests;

// #277: methods whose parameters cross the managed/native boundary are positional
// contracts. Reordering one rewrites the declaration and managed callers
// consistently — it compiles and shadow-verifies clean — but the native side
// still reads the OLD slot order at runtime, with no diagnostic.
public sealed class ReorderPlannerInteropTests
{
    [Fact]
    public void BuildPlan_Never_Reorders_A_DllImport_Extern_Method()
    {
        var syntaxTree
            = CSharpSyntaxTree
                .ParseText(
                    """
                using System.Runtime.InteropServices;
                static class Native
                {
                    [DllImport("libc")]
                    public static extern int f(long size, int fd);
                }
                class Use { int Go() => Native.f(4096, 1); }
                """);

        var reorderPlan
            = new ReorderPlanner(
                FileSetCompilation
                    .Create(
                        [
                            syntaxTree
                        ]))
                .BuildPlan();

        Assert
            .Empty(
                reorderPlan
                    .Permutations);
    }

    [Fact]
    public void BuildPlan_Never_Reorders_A_LibraryImport_Partial_Method()
    {
        // The [LibraryImport] source generator is NOT running in this compilation
        // (the partial has no implementation half) — the attribute alone must
        // mark the method as a native positional contract.
        var syntaxTree
            = CSharpSyntaxTree
                .ParseText(
                    """
                using System.Runtime.InteropServices;
                static partial class Native
                {
                    [LibraryImport("libc")]
                    internal static partial int g(long size, int fd);
                }
                class Use { int Go() => Native.g(4096, 1); }
                """);

        var reorderPlan
            = new ReorderPlanner(
                FileSetCompilation
                    .Create(
                        [
                            syntaxTree
                        ]))
                .BuildPlan();

        Assert
            .Empty(
                reorderPlan
                    .Permutations);
    }

    [Fact]
    public void BuildPlan_Never_Reorders_A_Member_Of_A_ComImport_Interface()
    {
        var syntaxTree
            = CSharpSyntaxTree
                .ParseText(
                    """
                using System.Runtime.InteropServices;
                [ComImport]
                [Guid("00000000-0000-0000-0000-000000000001")]
                [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
                interface IComThing
                {
                    void Send(long size, int fd);
                }
                """);

        var reorderPlan
            = new ReorderPlanner(
                FileSetCompilation
                    .Create(
                        [
                            syntaxTree
                        ]))
                .BuildPlan();

        Assert
            .Empty(
                reorderPlan
                    .Permutations);
    }

    [Fact]
    public void BuildPlan_Never_Reorders_An_Indexer_Of_A_ComImport_Interface()
    {
        var syntaxTree
            = CSharpSyntaxTree
                .ParseText(
                    """
                using System.Runtime.InteropServices;
                [ComImport]
                [Guid("00000000-0000-0000-0000-000000000002")]
                [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
                interface IComTable
                {
                    int this[long row, int column] { get; }
                }
                """);

        var reorderPlan
            = new ReorderPlanner(
                FileSetCompilation
                    .Create(
                        [
                            syntaxTree
                        ]))
                .BuildPlan();

        Assert
            .Empty(
                reorderPlan
                    .Permutations);
    }

    [Fact]
    public void BuildPlan_Never_Reorders_An_UnmanagedCallersOnly_Callback()
    {
        // Native code invokes the callback through a function pointer — the
        // unmanaged side pushes arguments by SLOT, so the parameter order is an
        // ABI even though the method body is fully managed.
        var syntaxTree
            = CSharpSyntaxTree
                .ParseText(
                    """
                using System.Runtime.InteropServices;
                static class Callbacks
                {
                    [UnmanagedCallersOnly]
                    public static int OnEvent(long payload, int code) => code;
                }
                """);

        var reorderPlan
            = new ReorderPlanner(
                FileSetCompilation
                    .Create(
                        [
                            syntaxTree
                        ]))
                .BuildPlan();

        Assert
            .Empty(
                reorderPlan
                    .Permutations);
    }

    [Fact]
    public void BuildPlan_Still_Reorders_The_Same_Shape_Without_Interop_Attributes()
    {
        // Control: the shapes above are blocked BY the interop gate, not by some
        // broader filter — the identical managed method still reorders.
        var syntaxTree
            = CSharpSyntaxTree
                .ParseText(
                    """
                static class Managed
                {
                    public static int f(long size, int fd) => fd;
                }
                class Use { int Go() => Managed.f(4096, 1); }
                """);

        var reorderPlan
            = new ReorderPlanner(
                FileSetCompilation
                    .Create(
                        [
                            syntaxTree
                        ]))
                .BuildPlan();

        Assert
            .Single(
                reorderPlan
                    .Permutations);
    }
}
