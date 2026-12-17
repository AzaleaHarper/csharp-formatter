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
    public void All_Assignments_In_Declaring_File_Is_False_For_A_Generated_Tree_Assignment()
    {
        // The "generated" partial is just a second tree with a different FilePath (csf's #150
        // generated trees are exactly this — distinct-path trees in the compilation). An
        // assignment there is unrewritable, so the field is KEPT.
        AssertAllAssignmentsInDeclaringFile(
            declaringSource: "partial class C { private int _x; }",
            expected: false,
            otherFilePath: "/proj/obj/generated/C.g.cs",
            otherSource: "partial class C { void G(){ _x = 7; } }");
    }

    [Fact]
    public void All_Assignments_In_Declaring_File_Is_False_For_A_Sibling_Partial_Assignment()
    {
        // The assignment to `_x` lives in a hand-written sibling partial (different FilePath).
        // csf rewrites one file per pass, so it cannot delete that assignment → KEEP.
        AssertAllAssignmentsInDeclaringFile(
            declaringSource: "partial class C { private int _x; }",
            expected: false,
            otherFilePath: "/proj/C.Other.cs",
            otherSource: "partial class C { void S(){ _x = 3; } }");
    }

    [Fact]
    public void All_Assignments_In_Declaring_File_Is_False_For_A_Sibling_Ref_Argument()
    {
        // A `ref`/`out` argument is a write to the field. One living in a sibling partial is
        // unrewritable → KEEP, even though the syntax is not an AssignmentExpression.
        AssertAllAssignmentsInDeclaringFile(
            declaringSource: "partial class C { private int _x; }",
            expected: false,
            otherFilePath: "/proj/C.Other.cs",
            otherSource: "partial class C { void M(ref int v){} void S(){ M(ref _x); } }");
    }

    [Fact]
    public void All_Assignments_In_Declaring_File_Is_True_When_All_Assignments_Are_In_The_Declaring_File()
    {
        // Both the initializer and the in-method assignment live in the declaring file → true.
        AssertAllAssignmentsInDeclaringFile(
            declaringSource: "partial class C { private int _x = 1; void M(){ _x = 2; } }",
            expected: true,
            otherFilePath: "/proj/C.Other.cs",
            otherSource: "partial class C { void Unrelated(){ } }");
    }

    // Builds a TWO-tree compilation: `_x` is declared in `declaringSource` (FilePath
    // "/proj/Declaring.cs") and `otherSource` lives at `otherFilePath`. The model handed to the
    // predicate is bound to the DECLARING tree (as production rewrites the declaring file). The
    // assertion pins the verdict so a "true" is never vacuous.
    private static void AssertAllAssignmentsInDeclaringFile(
        string declaringSource,
        bool expected,
        string otherFilePath,
        string otherSource)
    {
        const string declaringFilePath
            = "/proj/Declaring.cs";

        var declaringTree
            = CSharpSyntaxTree
                .ParseText(
                    declaringSource,
                    path: declaringFilePath);

        var otherTree
            = CSharpSyntaxTree
                .ParseText(
                    otherSource,
                    path: otherFilePath);

        var cSharpCompilation
            = CSharpCompilation
                .Create(
                    assemblyName: "AssignProbe",
                    options: new CSharpCompilationOptions(
                        OutputKind.DynamicallyLinkedLibrary),
                    references: [
                        MetadataReference
                            .CreateFromFile(
                                typeof(object)
                                    .Assembly
                                    .Location)
                    ],
                    syntaxTrees: [
                        declaringTree,
                        otherTree
                    ]);

        var semanticModel
            = cSharpCompilation
                .GetSemanticModel(
                    declaringTree);

        var iFieldSymbol
            = declaringTree
                .GetRoot()
                .DescendantNodes()
                .OfType<VariableDeclaratorSyntax>()
                .Select(
                    declarator => semanticModel
                        .GetDeclaredSymbol(
                            declarator))
                .OfType<IFieldSymbol>()
                .Single(
                    symbol => symbol.Name == "_x");

        Assert
            .Equal(
                expected,
                UnusedMemberSafety
                    .AllAssignmentsInDeclaringFile(
                        iFieldSymbol,
                        semanticModel));
    }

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
                .Single(
                    method => !method
                        .IsImplicitlyDeclared);

        Assert
            .False(
                UnusedMemberSafety
                    .IsRemovableShape(
                        iMethodSymbol,
                        model));
    }

    [Fact]
    public void Explicit_Interface_Implementation_Is_Not_A_Removable_Shape()
    {
        // `void IFoo.M(){}` reports DeclaredAccessibility==Private and MethodKind==
        // ExplicitInterfaceImplementation. A caller binds to the interface member, not this concrete
        // impl, so reachability would never anchor it — removing it would break the interface
        // contract (CS0535). The shape gate excludes it.
        var (
            model,
            type)
            = TypeNamed(
                "interface IFoo { void M(); } class C : IFoo { void IFoo.M(){} }",
                "C");

        var iMethodSymbol
            = type
                .GetMembers()
                .OfType<IMethodSymbol>()
                .Single(
                    method => method
                        .MethodKind
                        == MethodKind.ExplicitInterfaceImplementation);

        Assert
            .False(
                UnusedMemberSafety
                    .IsRemovableShape(
                        iMethodSymbol,
                        model));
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

        Assert
            .False(
                UnusedMemberSafety
                    .IsRemovableShape(
                        MemberNamed(
                            "P",
                            type),
                        model));
    }

    [Fact]
    public void Has_Errors_Is_False_For_A_Clean_File()
    {
        var (
            model,
            _)
            = TypeNamed(
                "class C { private int _x; }",
                "C");

        Assert
            .False(
                UnusedMemberSafety
                    .HasErrors(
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

        Assert
            .True(
                UnusedMemberSafety
                    .HasErrors(
                        model));
    }

    // A MemberAccess that binds to a FIELD is pure (allow); to a PROPERTY is not (deny). The
    // SemanticModel symbol is what distinguishes them — same syntax shape, different verdict.
    [Fact]
    public void Is_Side_Effect_Free_Distinguishes_Field_Access_From_Property_Access()
    {
        var (
            fieldAccess,
            fieldModel)
            = RhsOf(
                "other.Field",
                extraMembers: "private D other = null;",
                extraTypes: "class D { public int Field; public int Prop => 1; }");

        Assert
            .True(
                UnusedMemberSafety
                    .IsSideEffectFree(
                        fieldAccess,
                        fieldModel));

        var (
            propertyAccess,
            propertyModel)
            = RhsOf(
                "other.Prop",
                extraMembers: "private D other = null;",
                extraTypes: "class D { public int Field; public int Prop => 1; }");

        Assert
            .False(
                UnusedMemberSafety
                    .IsSideEffectFree(
                        propertyAccess,
                        propertyModel));
    }

    [Theory]
    [InlineData("F()")] // invocation — may have side effects
    [InlineData("new object()")] // object creation
    [InlineData("P")] // property access — the getter may have side effects
    [InlineData("this.P")] // qualified property access
    [InlineData("P + 1")] // pure op over an impure operand → impure
    [InlineData("F() + 1")] // pure op over an impure operand → impure
    [InlineData("Items[0]")] // element access / indexer
    [InlineData("default(int) is 0 ? F() : 0")] // conditional with an impure arm
    public void Is_Side_Effect_Free_Is_False_For_Impure_Rhs(
        string rhs)
    {
        var (
            expression,
            model)
            = RhsOf(
                rhs,
                extraMembers: "private int F() => 1; private int P => 1; private int[] Items => null;");

        Assert
            .False(
                UnusedMemberSafety
                    .IsSideEffectFree(
                        expression,
                        model));
    }

    // A RHS that references a field/local/parameter/const is pure (a bare read of a storage
    // location, no getter to run). `_other` is another field; `K` is a const.
    [Theory]
    [InlineData("_other")]
    [InlineData("_other + 1")]
    [InlineData("K")]
    [InlineData("K + _other")]
    public void Is_Side_Effect_Free_Is_True_For_Field_And_Const_References(
        string rhs)
    {
        var (
            expression,
            model)
            = RhsOf(
                rhs,
                extraMembers: "private int _other; private const int K = 1;");

        Assert
            .True(
                UnusedMemberSafety
                    .IsSideEffectFree(
                        expression,
                        model));
    }

    [Theory]
    // Arithmetic / concat / comparison / logical / unary / paren / cast over pure operands.
    [InlineData("1 + 2 * 3")]
    [InlineData("\"a\" + \"b\"")]
    [InlineData("1 < 2 && 3 >= 4")]
    [InlineData("!false")]
    [InlineData("-1")]
    [InlineData("(1 + 2)")]
    [InlineData("(long)1")]
    // Leaf pure forms.
    [InlineData("0")]
    [InlineData("\"hello\"")]
    [InlineData("true")]
    [InlineData("default")]
    [InlineData("default(int)")]
    [InlineData("nameof(C)")]
    public void Is_Side_Effect_Free_Is_True_For_Pure_Rhs(
        string rhs)
    {
        var (
            expression,
            model)
            = RhsOf(
                rhs);

        Assert
            .True(
                UnusedMemberSafety
                    .IsSideEffectFree(
                        expression,
                        model));
    }

    // Builds a compilation `class C { private int _rhs = <rhs>; <extraMembers> } <extraTypes>`
    // and returns the initializer expression bound against the model. The field is named `_rhs`
    // so its initializer is the single expression under test.
    private static (ExpressionSyntax Expression, SemanticModel Model) RhsOf(
        string rhs,
        string extraMembers = "",
        string extraTypes = "")
    {
        var source
            = $"class C {{ private object _rhs = {rhs}; {extraMembers} }} {extraTypes}";

        var syntaxTree
            = CSharpSyntaxTree
                .ParseText(
                    source);

        var semanticModel
            = CSharpCompilation
                .Create(
                    assemblyName: "RhsProbe",
                    options: new CSharpCompilationOptions(
                        OutputKind.DynamicallyLinkedLibrary),
                    references: [
                        MetadataReference
                            .CreateFromFile(
                                typeof(object)
                                    .Assembly
                                    .Location)
                    ],
                    syntaxTrees: [
                        syntaxTree
                    ])
                .GetSemanticModel(
                    syntaxTree);

        var expressionSyntax
            = syntaxTree
                .GetRoot()
                .DescendantNodes()
                .OfType<VariableDeclaratorSyntax>()
                .First(
                    declarator => declarator.Identifier.ValueText == "_rhs")
                .Initializer!
                .Value;

        return (
            expressionSyntax,
            semanticModel);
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

        Assert
            .True(
                UnusedMemberSafety
                    .IsProtectedByAttribute(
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

        Assert
            .True(
                UnusedMemberSafety
                    .IsProtectedByAttribute(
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

        Assert
            .True(
                UnusedMemberSafety
                    .IsProtectedByAttribute(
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

        Assert
            .False(
                UnusedMemberSafety
                    .IsProtectedByAttribute(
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
                .Single(
                    method => method
                        .MethodKind
                        == MethodKind.UserDefinedOperator);

        Assert
            .False(
                UnusedMemberSafety
                    .IsRemovableShape(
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
                .Single(
                    method => method
                        .IsPartialDefinition);

        Assert
            .False(
                UnusedMemberSafety
                    .IsRemovableShape(
                        iMethodSymbol,
                        model));
    }

    [Fact]
    public void Partial_Method_Implementation_Is_Not_A_Removable_Shape()
    {
        // The IMPLEMENTATION part of a partial method (`partial void P(){...}`, IsPartialDefinition
        // ==false) is NOT caught by the IsPartialDefinition-only check, yet removing a split partial
        // is a cross-file edit csf does not do. The shape gate excludes ANY partial part — the impl
        // (PartialDefinitionPart is not null) as well as the definition. GetMembers returns only the
        // definition symbol, so the impl symbol is bound from its declaration syntax directly.
        var (
            model,
            _)
            = TypeNamed(
                "partial class C { private partial void P(); private partial void P() { } }",
                "C");

        var iMethodSymbol
            = DeclaredMethodSymbol(
                model,
                method => method
                    .Body is not null);

        Assert
            .False(
                UnusedMemberSafety
                    .IsRemovableShape(
                        iMethodSymbol,
                        model));
    }

    // The IMethodSymbol of the method DECLARATION matching the predicate, bound from its syntax via
    // the model. Used to reach a symbol GetMembers does not surface separately — the implementation
    // part of a partial method (GetMembers returns only the definition).
    private static IMethodSymbol DeclaredMethodSymbol(
        SemanticModel model,
        System.Func<MethodDeclarationSyntax, bool> predicate)
        => model
            .SyntaxTree
            .GetRoot()
            .DescendantNodes()
            .OfType<MethodDeclarationSyntax>()
            .Where(
                predicate)
            .Select(
                declaration => model
                    .GetDeclaredSymbol(
                        declaration))
            .OfType<IMethodSymbol>()
            .First();

    [Fact]
    public void Private_Field_Is_A_Removable_Shape()
    {
        var (
            model,
            type)
            = TypeNamed(
                "class C { private int _x; }",
                "C");

        Assert
            .True(
                UnusedMemberSafety
                    .IsRemovableShape(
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

        Assert
            .True(
                UnusedMemberSafety
                    .IsRemovableShape(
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

        Assert
            .False(
                UnusedMemberSafety
                    .IsRemovableShape(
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

        Assert
            .False(
                UnusedMemberSafety
                    .IsRemovableShape(
                        MemberNamed(
                            "X",
                            type),
                        model));
    }

    private static (SemanticModel Model, INamedTypeSymbol Type) TypeNamed(
        string source,
        string typeName)
    {
        var syntaxTree
            = CSharpSyntaxTree
                .ParseText(
                    source);

        var cSharpCompilation
            = CSharpCompilation
                .Create(
                    assemblyName: "SafetyProbe",
                    options: new CSharpCompilationOptions(
                        OutputKind.DynamicallyLinkedLibrary),
                    references: [
                        MetadataReference
                            .CreateFromFile(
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
                .Select(
                    declaration => semanticModel
                        .GetDeclaredSymbol(
                            declaration))
                .OfType<INamedTypeSymbol>()
                .First(
                    symbol => symbol.Name == typeName);

        return (
            semanticModel,
            iNamedTypeSymbol);
    }

    private static ISymbol MemberNamed(
        string name,
        INamedTypeSymbol type)
        => type
            .GetMembers(
                name)
            .First();
}
