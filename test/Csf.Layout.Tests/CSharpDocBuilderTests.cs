using Csf.Render;
using Csf.Workspace;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Csf.Layout.Tests;

public class CSharpDocBuilderTests
{
    private readonly DocRenderer _renderer
        = new();

    [Fact]
    public void A_Single_Access_Argument_Chops_As_A_Value_Chain_Does()
    {
        // An argument lays out as the same expression does anywhere (spec § 3): a link on a
        // value receiver chops (spec § 4).
        var source
            = """public class C { int M(System.Collections.Generic.Dictionary<int, int> map, Holder holder) { return map.TryGetValue(holder.Id, out var v) ? v : 0; } }""";

        var compilationUnitSyntax
            = (CompilationUnitSyntax)CSharpSyntaxTree
                .ParseText(
                    source)
                .GetRoot();

        var output
            = _renderer
                .Render(
                    CSharpDocBuilder
                        .Build(
                            CSharpDocBuilder
                                .Rewrite(
                                    compilationUnitSyntax)));

        Assert
            .Contains(
                "                holder\n                    .Id,",
                output);
    }

    [Fact]
    public void Block_Namespace_Is_Rewritten_To_File_Scoped()
    {
        // Plan 2 / Task 22 added block-scoped namespace support; Plan 3 Task 5's
        // FileScopedNamespaceRewriter rewrites a sole block-scoped namespace to
        // file-scoped form per spec § 6.
        var source
            = "namespace Foo { public class Bar { } }";

        Assert
            .Equal(
                "namespace Foo;\n\npublic class Bar { }\n",
                _renderer
                    .Render(
                        CSharpDocBuilder
                            .BuildFromSource(
                                source)));
    }

    [Fact]
    public void Delegate_Inside_File_Scoped_Namespace()
    {
        var source
            = "namespace Foo;\n\npublic delegate void D();\n";

        Assert
            .Equal(
                "namespace Foo;\n\npublic delegate void D();\n",
                _renderer
                    .Render(
                        CSharpDocBuilder
                            .BuildFromSource(
                                source)));
    }

    [Fact]
    public void Empty_File_Produces_Empty_Output()
    {
        var doc
            = CSharpDocBuilder
                .BuildFromSource(
                    "");

        Assert
            .Equal(
                "",
                _renderer
                    .Render(
                        doc));
    }

    [Fact]
    public void Enum_Inside_File_Scoped_Namespace()
    {
        var source
            = "namespace Foo;\n\npublic enum Color { Red, }\n";

        Assert
            .Equal(
                "namespace Foo;\n\npublic enum Color\n{\n    Red,\n}\n",
                _renderer
                    .Render(
                        CSharpDocBuilder
                            .BuildFromSource(
                                source)));
    }

    [Fact]
    public void File_Scoped_Namespace_With_Empty_Class()
    {
        var source
            = "namespace Foo;\n\npublic class Bar { }\n";

        var doc
            = CSharpDocBuilder
                .BuildFromSource(
                    source);

        Assert
            .Equal(
                "namespace Foo;\n\npublic class Bar { }\n",
                _renderer
                    .Render(
                        doc));
    }

    // A hole the author wrote across lines (C# 11+) is laid out as code: its chain chops
    // as it would anywhere else.
    [Fact]
    public void Interpolation_Hole_Written_Across_Lines_Is_Laid_Out_When_Newlines_Allowed()
    {
        var source
            = "class C { void M() { var s = $\"result is {someObject\n    .First().Second()}!\"; } }";

        var compilationUnitSyntax
            = (CompilationUnitSyntax)CSharpSyntaxTree
                .ParseText(
                    source)
                .GetRoot();

        var output
            = _renderer
                .Render(
                    CSharpDocBuilder
                        .Build(
                            CSharpDocBuilder
                                .Rewrite(
                                    compilationUnitSyntax),
                            model: null,
                            newlinesInInterpolationsAllowed: true));

        Assert
            .Contains(
                "{someObject\n",
                output);
    }

    // With newlines allowed (the default: file-only mode, a C# 11+ project) a hole
    // written on one line still stays on one line: a break inside a hole splits the
    // string it sits in.
    [Fact]
    public void Long_Interpolation_Hole_Stays_Flat_When_Newlines_Allowed()
    {
        var source
            = """class C { void M() { var s = $"result is {someObject.WithAVeryLongMethodName().AndAnotherLongOne().AndYetMoreChaining()}!"; } }""";

        var compilationUnitSyntax
            = (CompilationUnitSyntax)CSharpSyntaxTree
                .ParseText(
                    source)
                .GetRoot();

        var output
            = _renderer
                .Render(
                    CSharpDocBuilder
                        .Build(
                            CSharpDocBuilder
                                .Rewrite(
                                    compilationUnitSyntax),
                            model: null,
                            newlinesInInterpolationsAllowed: true));

        Assert
            .Contains(
                "$\"result is {someObject.WithAVeryLongMethodName().AndAnotherLongOne().AndYetMoreChaining()}!\"",
                output);
    }

    // A non-verbatim interpolation hole that is wide enough to overflow the line
    // budget would normally chop its chain across lines. Under a project below
    // C# 11 that is CS8967 — newlines inside a non-verbatim interpolated string
    // are a C# 11 feature. When newlinesInInterpolationsAllowed is false the hole
    // must stay on one physical line regardless of width.
    [Fact]
    public void Long_Interpolation_Hole_Stays_Flat_When_Newlines_Disallowed()
    {
        var source
            = """class C { void M() { var s = $"result is {someObject.WithAVeryLongMethodName().AndAnotherLongOne().AndYetMoreChaining()}!"; } }""";

        var compilationUnitSyntax
            = (CompilationUnitSyntax)CSharpSyntaxTree
                .ParseText(
                    source)
                .GetRoot();

        var output
            = _renderer
                .Render(
                    CSharpDocBuilder
                        .Build(
                            CSharpDocBuilder
                                .Rewrite(
                                    compilationUnitSyntax),
                            model: null,
                            newlinesInInterpolationsAllowed: false));

        Assert
            .Contains(
                "$\"result is {someObject.WithAVeryLongMethodName().AndAnotherLongOne().AndYetMoreChaining()}!\"",
                output);
    }

    [Fact]
    public void Semantic_Rewrite_Leaves_An_Exhaustive_Union_Switch_Alone()
    {
        const string source
            = """
            public record Dog(string Name);
            public record Cat(string Name);
            public union Pet(Dog, Cat);
            public static class Shelter
            {
                public static string Describe(Pet pet) => pet switch { Dog dog => dog.Name, Cat cat => cat.Name };
            }
            """;

        var syntaxTree
            = CSharpSyntaxTree
                .ParseText(
                    source);

        var rewritten
            = CSharpDocBuilder
                .Rewrite(
                    (CompilationUnitSyntax)syntaxTree
                        .GetRoot(),
                    model: SemanticModelProvider
                        .ForSingleTree(
                            syntaxTree));

        Assert
            .Equal(
                [
                    "Dog dog => dog.Name",
                    "Cat cat => cat.Name"
                ],
                rewritten
                    .DescendantNodes()
                    .OfType<SwitchExpressionArmSyntax>()
                    .Select(
                        arm => arm
                            .ToString()));

        Assert
            .Empty(
                SemanticModelProvider
                    .ForSingleTree(
                        rewritten
                            .SyntaxTree)
                    .Compilation
                    .GetDiagnostics()
                    .Where(
                        diagnostic => diagnostic
                            .Severity
                            == DiagnosticSeverity.Error));
    }

    [Fact]
    public void Single_Using_Renders_With_Hard_Line_After()
    {
        var doc
            = CSharpDocBuilder
                .BuildFromSource(
                    "using System;");

        Assert
            .Equal(
                "using System;\n",
                _renderer
                    .Render(
                        doc));
    }

    [Fact]
    public void Top_Level_Delegate_Dispatches_Through_Builder()
    {
        var source
            = "public delegate void D();";

        Assert
            .Equal(
                "public delegate void D();\n",
                _renderer
                    .Render(
                        CSharpDocBuilder
                            .BuildFromSource(
                                source)));
    }

    [Fact]
    public void Top_Level_Enum_Dispatches_Through_Builder()
    {
        var source
            = "public enum Color { Red, }";

        Assert
            .Equal(
                "public enum Color\n{\n    Red,\n}\n",
                _renderer
                    .Render(
                        CSharpDocBuilder
                            .BuildFromSource(
                                source)));
    }

    [Fact]
    public void Using_Plus_File_Scoped_Namespace_Plus_Class()
    {
        var source
            = """
            using System;

            namespace Foo;

            public class Bar { }

            """;

        var doc
            = CSharpDocBuilder
                .BuildFromSource(
                    source);

        Assert
            .Equal(
                "using System;\n\nnamespace Foo;\n\npublic class Bar { }\n",
                _renderer
                    .Render(
                        doc));
    }
}
