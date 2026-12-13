using Csf.Render;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Csf.Layout.Tests;

public sealed class UsingsSeparateGroupsTests
{
    [Fact]
    public void Blank_Line_Separates_First_Segment_Groups_When_Enabled()
    {
        var output
            = Render(
                separateImportDirectiveGroups: true,
                source: "using System;\nusing System.Text;\nusing Zebra;\nclass C { }\n");

        Assert
            .Contains(
                "using System.Text;\n\nusing Zebra;",
                output);

        Assert
            .DoesNotContain(
                "using System;\n\nusing System.Text;",
                output);
    }

    [Fact]
    public void Blank_Line_Separates_Kinds_Even_With_The_Same_Root_Segment()
    {
        // `using System;` (regular) and `using static System.Math;` (static) share the root
        // segment "System" but differ in KIND — dotnet format separates them with a blank.
        var output
            = Render(
                separateImportDirectiveGroups: true,
                source: "using System;\nusing static System.Math;\nclass C { }\n");

        Assert
            .Contains(
                "using System;\n\nusing static System.Math;",
                output);
    }

    [Fact]
    public void No_Blank_Lines_When_Disabled()
    {
        var output
            = Render(
                separateImportDirectiveGroups: false,
                source: "using System;\nusing System.Text;\nusing Zebra;\nclass C { }\n");

        Assert
            .Contains(
                "using System;\nusing System.Text;\nusing Zebra;",
                output);
    }

    private static string Render(
        bool separateImportDirectiveGroups,
        string source)
    {
        var compilationUnitSyntax
            = (CompilationUnitSyntax)CSharpSyntaxTree
                .ParseText(
                    source)
                .GetRoot();

        var doc
            = CSharpDocBuilder
                .Build(
                    compilationUnitSyntax,
                    model: null,
                    newlinesInInterpolationsAllowed: true,
                    separateImportDirectiveGroups: separateImportDirectiveGroups);

        return new DocRenderer()
            .Render(
                doc);
    }
}
