using Csf.Layout.Visitors;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Csf.Layout.Tests.Visitors;

/// <summary>
/// Tests for <see cref="ReceiverClassifier"/> with a semantic model of one file and no
/// project, as csf has when it formats a file without loading its project. The receiver
/// asked about is the name the source marks with <c>^</c>.
/// </summary>
public sealed class ReceiverClassifierTests
{
    private const string Holder
        = "public class Holder { public int Count; public static Holder Empty; } ";

    private const string Roles
        = "public CrewPositions CrewPositions { get; } ";

    // A resolved type: the model answers for the member the code reaches.
    [Theory]
    [InlineData(
        "the type's static member",
        "public Holder Holder { get; } public Holder M() => ^Holder.Empty;",
        false)]
    [InlineData(
        "the property's instance member",
        "public Holder Holder { get; } public int M() => ^Holder.Count;",
        true)]
    [InlineData(
        "the property's instance member, in a constant",
        "public Holder Holder { get; } public bool Has(int count = ^Holder.Count) => true;",
        true)]
    [InlineData(
        "the property's instance member, in static code",
        "public Holder Holder { get; } public static int M() => ^Holder.Count;",
        true)]
    public void A_Resolved_Type_Is_The_Models_To_Answer(
        string because,
        string members,
        bool chops)
        => Assert
            .True(
                ReceiverChops(
                    Holder
                        + "public class R { "
                        + members
                        + " }")
                    == chops,
                because);

    // Elsewhere both meanings are open, and the model's answer, the variable, stands.
    [Theory]
    [InlineData(
        "an instance method",
        $"{Roles}public bool M() => ^CrewPositions.HasFlag(default);")]
    [InlineData(
        "a lambda in an instance method",
        Roles
            + "public void M() { System.Func<bool> f = () => ^CrewPositions.HasFlag(default); }")]
    [InlineData(
        "a local function in an instance method",
        Roles
            + "public void M() { bool F() => ^CrewPositions.HasFlag(default); }")]
    [InlineData(
        "its own setter, which can read its getter",
        "public CrewPositions CrewPositions { get => default; set => _ = ^CrewPositions.HasFlag(value); }")]
    [InlineData(
        "a static property in a static method",
        "public static CrewPositions CrewPositions { get; } public static bool M() => ^CrewPositions.HasFlag(default);")]
    [InlineData(
        "a static property in a static field's initializer",
        "public static CrewPositions CrewPositions { get; } public static bool Copy = ^CrewPositions.HasFlag(default);")]
    [InlineData(
        "another local's initializer",
        Roles
            + "public void M() { var copy = ^CrewPositions.HasFlag(default); }")]
    [InlineData(
        "a local in its method",
        "public bool M() { CrewPositions CrewPositions = default; return ^CrewPositions.HasFlag(default); }")]
    [InlineData(
        "a parameter in its static method",
        "public static bool M(CrewPositions CrewPositions) => ^CrewPositions.HasFlag(default);")]
    [InlineData(
        "an unresolved type of another name, in a constant",
        "public Holder Current { get; } public bool Has(int count = ^Current.Count) => true;")]
    public void Elsewhere_The_Name_Is_The_Variable(
        string because,
        string members)
        => Assert
            .True(
                ReceiverChops(
                    "public class R { "
                        + members
                        + " }"),
                because);

    // The property's getter in another file of a partial class is not this file's text,
    // whatever positions it spans there.
    [Fact]
    public void Its_Getter_In_Another_File_Is_Not_Where_It_Is_Read()
        => Assert
            .True(
                ReceiverChops(
                    "public partial class R { /* a read placed after the other file's getter starts */ public bool M() => ^CrewPositions.HasFlag(default); }",
                    "public partial class R { public CrewPositions CrewPositions { get { /* a getter long enough to span the other file's read */ return default; } } }"));

    // C# "Color Color": a variable named as its type, the type unresolved. Where C# leaves
    // only the type as the name's meaning, the receiver is the type and its member stays with
    // it (2026-12-13).
    [Theory]
    [InlineData(
        "a parameter's default value",
        Roles
            + "public bool Has(CrewPositions roles = ^CrewPositions.Pilot) => true;")]
    [InlineData(
        "a parameter's default value, deep in it",
        Roles
            + "public bool Has(CrewPositions roles = CrewPositions.Pilot | (^CrewPositions.Steward)) => true;")]
    [InlineData(
        "an attribute's argument",
        Roles + "[Roles(^CrewPositions.Pilot)] public void M() { }")]
    [InlineData(
        "an attribute's array",
        Roles + "[Roles(new[] { ^CrewPositions.Pilot })] public void M() { }")]
    [InlineData(
        "an attribute's collection expression",
        Roles + "[Roles([^CrewPositions.Pilot])] public void M() { }")]
    [InlineData(
        "a constant field, beside a static property",
        "public static CrewPositions CrewPositions { get; } public const CrewPositions All = ^CrewPositions.Pilot;")]
    [InlineData(
        "a case label",
        Roles
            + "public int M() { switch (CrewPositions) { case ^CrewPositions.Pilot: return 1; } return 0; }")]
    [InlineData(
        "a switch arm's constant",
        Roles
            + "public int M() => CrewPositions switch { ^CrewPositions.Pilot => 1, _ => 0 };")]
    [InlineData(
        "a relational pattern",
        $"{Roles}public bool M() => CrewPositions is > ^CrewPositions.Pilot;")]
    [InlineData(
        "a local constant",
        Roles
            + "public void M() { const CrewPositions all = ^CrewPositions.Pilot; }")]
    [InlineData(
        "an enum member's value",
        Roles + "enum Copy { A = ^CrewPositions.Pilot, }")]
    [InlineData(
        "an enum member's value, beside a static property",
        "public static CrewPositions CrewPositions { get; } enum Copy { A = ^CrewPositions.Pilot, }")]
    [InlineData(
        "a static method",
        $"{Roles}public static CrewPositions All() => ^CrewPositions.Pilot;")]
    [InlineData(
        "a static property",
        Roles
            + "public static CrewPositions All { get { return ^CrewPositions.Pilot; } }")]
    [InlineData(
        "an operator",
        Roles
            + "public static implicit operator CrewPositions(R r) => ^CrewPositions.Pilot;")]
    [InlineData(
        "a static lambda",
        Roles
            + "public void M() { System.Func<CrewPositions> f = static () => ^CrewPositions.Pilot; }")]
    [InlineData(
        "a static local function",
        Roles
            + "public void M() { static CrewPositions F() => ^CrewPositions.Pilot; }")]
    [InlineData(
        "a field's initializer",
        $"{Roles}public CrewPositions Default = ^CrewPositions.Pilot;")]
    [InlineData(
        "a property's initializer",
        Roles
            + "public CrewPositions Default { get; } = ^CrewPositions.Pilot;")]
    [InlineData(
        "a constructor initializer",
        Roles
            + "public R() : this(^CrewPositions.Pilot) { } public R(CrewPositions roles) { }")]
    [InlineData(
        "its own getter",
        "public CrewPositions CrewPositions => ^CrewPositions.Pilot;")]
    [InlineData(
        "its own get accessor",
        "public CrewPositions CrewPositions { get { return ^CrewPositions.Pilot; } }")]
    [InlineData(
        "a static property's own initializer",
        "public static CrewPositions CrewPositions { get; } = ^CrewPositions.Pilot;")]
    [InlineData(
        "a static field's own initializer",
        "public static CrewPositions CrewPositions = ^CrewPositions.Pilot;")]
    [InlineData(
        "a local's own initializer",
        "public void M() { CrewPositions CrewPositions = ^CrewPositions.Pilot; }")]
    public void Where_Only_The_Type_Can_Be_Meant_The_Name_Is_The_Type(
        string because,
        string members)
        => Assert
            .False(
                ReceiverChops(
                    "public class R { "
                        + members
                        + " }"),
                because);

    private static bool ReceiverChops(
        string marked,
        string otherFile = "")
    {
        var at
            = marked
                .IndexOf(
                    '^');

        var syntaxTree
            = CSharpSyntaxTree
                .ParseText(
                    marked
                        .Remove(
                            at,
                            1));

        var receiver
            = syntaxTree.GetRoot().FindToken(at).Parent as IdentifierNameSyntax;

        Assert
            .True(
                receiver is
                {
                    Parent: MemberAccessExpressionSyntax access
                }
                    && access.Expression == receiver,
                "the marked name is a member access's receiver");

        using var scope
            = SemanticContext
                .Enter(
                    CSharpCompilation
                        .Create(
                            "probe",
                            [
                                syntaxTree,
                                CSharpSyntaxTree
                                    .ParseText(
                                        otherFile),
                            ])
                        .GetSemanticModel(
                            syntaxTree));

        return ReceiverClassifier
            .ReceiverChops(
                receiver);
    }
}
