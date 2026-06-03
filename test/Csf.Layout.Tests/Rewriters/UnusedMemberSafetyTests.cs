using System.Linq;
using Csf.Layout.Rewriters.Semantic;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Csf.Layout.Tests.Rewriters;

/// <summary>
/// Focused unit tests for the <see cref="UnusedMemberSafety"/> floor predicates — each gate
/// exercised directly on a symbol resolved from a parsed compilation. Conservative-by-design:
/// every "keep" assertion guards against deleting live code.
/// </summary>
public sealed class UnusedMemberSafetyTests
{
    [Fact]
    public void Constructor_Is_Not_A_Removable_Shape()
    {
        // A private ctor with no caller is intentional design (singleton/factory) — excluded.
        var (
            model,
            type)
            = TypeNamed(
                "class C { private C() { } }",
                "C");

        var iMethodSymbol
            = type
                .Constructors
                .Single(method => !method.IsImplicitlyDeclared);

        Assert.False(
            UnusedMemberSafety.IsRemovableShape(
                iMethodSymbol,
                model));
    }

    private static (SemanticModel Model, INamedTypeSymbol Type) TypeNamed(
        string source,
        string typeName)
    {
        var syntaxTree
            = CSharpSyntaxTree.ParseText(
                source);

        var cSharpCompilation
            = CSharpCompilation.Create(
                assemblyName: "SafetyProbe",
                options: new CSharpCompilationOptions(
                    OutputKind.DynamicallyLinkedLibrary),
                references: [
                    MetadataReference.CreateFromFile(
                        typeof(object)
                            .Assembly
                            .Location)
                ],
                syntaxTrees: [
                    syntaxTree
                ]);

        var semanticModel
            = cSharpCompilation
                .GetSemanticModel(
                    syntaxTree);

        var iNamedTypeSymbol
            = syntaxTree
                .GetRoot()
                .DescendantNodes()
                .OfType<TypeDeclarationSyntax>()
                .Select(declaration => semanticModel.GetDeclaredSymbol(declaration))
                .OfType<INamedTypeSymbol>()
                .First(symbol => symbol.Name == typeName);

        return (
            semanticModel,
            iNamedTypeSymbol);
    }

    [Fact]
    public void Extern_Method_Is_Not_A_Removable_Shape()
    {
        var (
            model,
            type)
            = TypeNamed(
                """using System.Runtime.InteropServices; class C { [DllImport("x")] private static extern void P(); }""",
                "C");

        Assert.False(
            UnusedMemberSafety.IsRemovableShape(
                MemberNamed(
                    "P",
                    type),
                model));
    }

    private static ISymbol MemberNamed(
        string name,
        INamedTypeSymbol type)
        => type
            .GetMembers(
                name)
            .First();

    [Fact]
    public void Has_Errors_Is_False_For_A_Clean_File()
    {
        var (
            model,
            _)
            = TypeNamed(
                "class C { private int _x; }",
                "C");

        Assert.False(
            UnusedMemberSafety.HasErrors(
                model));
    }

    [Fact]
    public void Has_Errors_Is_True_When_The_File_Has_An_Unresolved_Symbol()
    {
        // Undefined is CS0246 — the per-file picture is incomplete, so no removal is trusted.
        var (
            model,
            _)
            = TypeNamed(
                "class C { Undefined _f; }",
                "C");

        Assert.True(
            UnusedMemberSafety.HasErrors(
                model));
    }

    [Fact]
    public void Member_Of_A_Type_With_A_Serialization_Marker_Is_Protected()
    {
        // [Serializable] on the TYPE keeps every member, attributed or not.
        var (
            _,
            type)
            = TypeNamed(
                "[System.Serializable] class C { private int _x; }",
                "C");

        Assert.True(
            UnusedMemberSafety.IsProtectedByAttribute(
                MemberNamed(
                    "_x",
                    type)));
    }

    [Fact]
    public void Member_With_A_Custom_Attribute_Is_Protected()
    {
        // An UNKNOWN/custom attribute → keep (a framework csf does not model could use it).
        var (
            _,
            type)
            = TypeNamed(
                "class MyAttr : System.Attribute { } class C { [MyAttr] private int _x; }",
                "C");

        Assert.True(
            UnusedMemberSafety.IsProtectedByAttribute(
                MemberNamed(
                    "_x",
                    type)));
    }

    [Fact]
    public void Member_With_A_Known_Serialization_Attribute_Is_Protected()
    {
        var (
            _,
            type)
            = TypeNamed(
                """namespace System.Text.Json.Serialization { class JsonIncludeAttribute : System.Attribute { } } class C { [System.Text.Json.Serialization.JsonInclude] private int _x; }""",
                "C");

        Assert.True(
            UnusedMemberSafety.IsProtectedByAttribute(
                MemberNamed(
                    "_x",
                    type)));
    }

    [Fact]
    public void Member_With_No_Attribute_Is_Not_Protected()
    {
        var (
            _,
            type)
            = TypeNamed(
                "class C { private int _x; }",
                "C");

        Assert.False(
            UnusedMemberSafety.IsProtectedByAttribute(
                MemberNamed(
                    "_x",
                    type)));
    }

    [Fact]
    public void Operator_Is_Not_A_Removable_Shape()
    {
        var (
            model,
            type)
            = TypeNamed(
                "class C { public static C operator +(C a, C b) => a; }",
                "C");

        var iMethodSymbol
            = type
                .GetMembers()
                .OfType<IMethodSymbol>()
                .Single(method => method.MethodKind == MethodKind.UserDefinedOperator);

        Assert.False(
            UnusedMemberSafety.IsRemovableShape(
                iMethodSymbol,
                model));
    }

    [Fact]
    public void Partial_Method_Declaration_Is_Not_A_Removable_Shape()
    {
        var (
            model,
            type)
            = TypeNamed(
                "partial class C { private partial void P(); private partial void P() { } }",
                "C");

        var iMethodSymbol
            = type
                .GetMembers(
                    "P")
                .OfType<IMethodSymbol>()
                .Single(method => method.IsPartialDefinition);

        Assert.False(
            UnusedMemberSafety.IsRemovableShape(
                iMethodSymbol,
                model));
    }

    [Fact]
    public void Private_Field_Is_A_Removable_Shape()
    {
        var (
            model,
            type)
            = TypeNamed(
                "class C { private int _x; }",
                "C");

        Assert.True(
            UnusedMemberSafety.IsRemovableShape(
                MemberNamed(
                    "_x",
                    type),
                model));
    }

    [Fact]
    public void Private_Method_Is_A_Removable_Shape()
    {
        var (
            model,
            type)
            = TypeNamed(
                "class C { private void Helper() { } }",
                "C");

        Assert.True(
            UnusedMemberSafety.IsRemovableShape(
                MemberNamed(
                    "Helper",
                    type),
                model));
    }

    [Fact]
    public void Program_Entry_Point_Main_Is_Not_A_Removable_Shape()
    {
        // A `static Main` is the syntactic entry-point guard even when csf compiles as a lib.
        var (
            model,
            type)
            = TypeNamed(
                "class C { static void Main() { } }",
                "C");

        Assert.False(
            UnusedMemberSafety.IsRemovableShape(
                MemberNamed(
                    "Main",
                    type),
                model));
    }

    [Fact]
    public void Public_Field_Is_Not_A_Removable_Shape()
    {
        var (
            model,
            type)
            = TypeNamed(
                "class C { public int X; }",
                "C");

        Assert.False(
            UnusedMemberSafety.IsRemovableShape(
                MemberNamed(
                    "X",
                    type),
                model));
    }
}
