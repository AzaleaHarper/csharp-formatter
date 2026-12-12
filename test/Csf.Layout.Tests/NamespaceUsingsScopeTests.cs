using Csf.Render;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Csf.Layout.Tests;

/// <summary>
/// A <c>using</c> declared inside a namespace body resolves relative to that
/// namespace: <c>using Helpers;</c> inside <c>namespace Acme.Inner</c> binds
/// <c>Acme.Inner.Helpers</c>. The formatter must keep such usings in their
/// namespace scope — whether the namespace stays block-scoped (project below
/// C# 10) or is upgraded to file-scoped. Relocating a body using up to the
/// compilation unit changes its resolution to global and breaks the build
/// (CS0246), and stranding an ordinary using above a <c>global using</c> that
/// lives in a disabled <c>#if</c> branch breaks global-using ordering (CS8915).
/// Regression for MoreLINQ Cartesian.g.cs / Experimental/* / UnreachableException.cs.
/// </summary>
public sealed class NamespaceUsingsScopeTests
{
    private readonly DocRenderer _renderer
        = new();

    [Fact]
    public void Block_Kept_Keeps_Body_Using_Inside_The_Block()
    {
        // A project below C# 10 keeps the block namespace; the body using must
        // stay inside the braces, never lifted out to the compilation unit.
        const string source
            = """
            namespace Acme.Inner
            {
                using Helpers;

                class Widget { }
            }
            """;

        var formatted
            = Format(
                fileScopedNamespacesAllowed: false,
                source: source);

        Assert
            .Contains(
                "namespace Acme.Inner\n{",
                formatted);

        Assert
            .Contains(
                "using Helpers;",
                formatted);

        Assert
            .True(
                OpenBraceIndex(formatted) < UsingIndex(formatted),
                $"body using escaped the block:\n{formatted}");
    }

    private string Format(
        bool fileScopedNamespacesAllowed,
        string source)
    {
        var compilationUnitSyntax
            = (CompilationUnitSyntax)CSharpSyntaxTree
                .ParseText(
                    source)
                .GetRoot();

        return _renderer
            .Render(
                CSharpDocBuilder
                    .Build(
                        CSharpDocBuilder
                            .Rewrite(
                                compilationUnitSyntax,
                                fileScopedNamespacesAllowed)));
    }

    private static int OpenBraceIndex(
        string formatted)
        => formatted
            .IndexOf(
                '{');

    private static int UsingIndex(
        string formatted)
        => formatted
            .IndexOf(
                "using Helpers;",
                StringComparison.Ordinal);

    [Fact]
    public void Does_Not_Hoist_Ordinary_Using_Above_Global_Using_In_Disabled_Branch()
    {
        // The active (#else) branch carries `using System;` inside the namespace;
        // the disabled (#if) branch carries a `global using`. Hoisting `using
        // System;` to the top of the file would place it before the global using
        // once NET7_0_OR_GREATER is defined — CS8915.
        const string source
            = """
            #if NET7_0_OR_GREATER
            global using Unreachable = System.Exception;
            #else
            namespace Acme
            {
                using System;

                class Bar { }
            }
            #endif
            """;

        var formatted
            = Format(
                fileScopedNamespacesAllowed: true,
                source: source);

        // The disabled branch's global using is preserved verbatim...
        Assert
            .Contains(
                "global using Unreachable = System.Exception;",
                formatted);

        // ...and the active branch's ordinary using is not lifted above the
        // namespace (and therefore not above the global using).
        Assert
            .True(
                NamespaceIndex(
                    formatted)
                    < formatted
                        .IndexOf(
                            "using System;",
                            StringComparison.Ordinal),
                $"ordinary using hoisted above the namespace:\n{formatted}");
    }

    private static int NamespaceIndex(
        string formatted)
        => formatted
            .IndexOf(
                "namespace Acme",
                StringComparison.Ordinal);

    [Fact]
    public void FileScoped_Upgrade_Keeps_Body_Using_In_Namespace_Scope()
    {
        const string source
            = """
            namespace Acme.Inner
            {
                using Helpers;

                class Widget { }
            }
            """;

        var formatted
            = Format(
                fileScopedNamespacesAllowed: true,
                source: source);

        // Upgraded to file-scoped, the using is kept (not dropped)...
        Assert
            .Contains(
                "namespace Acme.Inner;",
                formatted);

        Assert
            .Contains(
                "using Helpers;",
                formatted);

        // ...and rendered BELOW the namespace declaration, so it still resolves
        // relative to Acme.Inner rather than being hoisted to global scope.
        Assert
            .True(
                NamespaceIndex(formatted) < UsingIndex(formatted),
                $"body using was hoisted above the namespace:\n{formatted}");
    }
}
