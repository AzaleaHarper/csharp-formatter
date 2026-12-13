using Csf.Layout.Rewriters;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace Csf.Layout.Tests.Rewriters;

public sealed class FileScopedNamespaceRewriterTests
{
    [Fact]
    public void Leaves_Already_File_Scoped_Alone()
    {
        const string input
            = "namespace Foo; class Bar { }";

        var output
            = Rewrite(
                input);

        Assert
            .Equal(
                input,
                output
                    .TrimEnd(
                        '\n',
                        '\r',
                        ' '));
    }

    [Fact]
    public void Leaves_Multi_Namespace_Files_Alone()
    {
        const string input
            = """
            namespace Foo { class A { } }
            namespace Bar { class B { } }
            """;

        var output
            = Rewrite(
                input);

        Assert
            .DoesNotContain(
                "namespace Foo;",
                output);

        Assert
            .DoesNotContain(
                "namespace Bar;",
                output);
    }

    [Fact]
    public void Leaves_Nested_Namespace_Alone()
    {
        // A file-scoped namespace cannot coexist with a block namespace in the
        // same file (CS8955), so a sole top-level namespace that itself nests
        // another namespace must be left in block form.
        const string input
            = """
            namespace Foo
            {
                namespace Bar { class C { } }
            }
            """;

        var output
            = Rewrite(
                input);

        Assert
            .DoesNotContain(
                "namespace Foo;",
                output);
    }

    [Fact]
    public void Preserves_Usings_And_Members()
    {
        const string input
            = """
            using System;
            namespace Foo
            {
                using System.Linq;
                class Bar { }
            }
            """;

        var output
            = Rewrite(
                input);

        Assert
            .Contains(
                "namespace Foo;",
                output);

        Assert
            .Contains(
                "using System.Linq",
                output);

        Assert
            .Contains(
                "class Bar",
                output);
    }

    [Fact]
    public void Rewrites_Single_Block_To_File_Scoped()
    {
        const string input
            = """
            namespace Foo
            {
                class Bar { }
            }
            """;

        var output
            = Rewrite(
                input);

        Assert
            .Contains(
                "namespace Foo;",
                output);

        Assert
            .DoesNotContain(
                "namespace Foo\n{",
                output);

        Assert
            .DoesNotContain(
                "namespace Foo {",
                output);
    }

    private static string Rewrite(
        string source)
        => new FileScopedNamespaceRewriter()
            .Visit(
                CSharpSyntaxTree
                    .ParseText(
                        source)
                    .GetRoot())
            .ToFullString();
}
