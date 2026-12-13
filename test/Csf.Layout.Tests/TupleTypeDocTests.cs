using Csf.Domain;
using Csf.Layout.Visitors;
using Csf.Render;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace Csf.Layout.Tests;

/// <summary>
/// Tests for <see cref="TupleTypeDoc"/>: a tuple type in a type fits or chops as a generic
/// argument list does (her ruling 2026-12-13), one element per line one level in, the closing
/// <c>)</c> on the last element's line. Each case builds the type
/// (<see cref="TypeReferenceVisitor.Build"/>) and renders it before <c> name;</c>, which
/// stands for what follows it on its line.
/// </summary>
public class TupleTypeDocTests
{
    private readonly DocRenderer _renderer
        = new();

    [Fact]
    public void A_List_Of_One_Holding_A_Tuple_Type_Keeps_Its_Line_And_The_Tuple_Chops()
    {
        Assert
            .Equal(
                "Task<(\n    ShipmentEventType EventTypeOfTheShipment,\n    NotificationKind NotificationKind)> name;",
                Render(
                    "Task<(ShipmentEventType EventTypeOfTheShipment, NotificationKind NotificationKind)>"));
    }

    [Fact]
    public void A_Tuple_Type_Holding_A_Comment_Stays_As_Written()
    {
        Assert
            .Equal(
                "(ShipmentEventType EventType, /* kind */ NotificationKind NotificationKindOfTheShipment) name;",
                Render(
                    "(ShipmentEventType EventType, /* kind */ NotificationKind NotificationKindOfTheShipment)"));
    }

    // In a flat interpolation hole a tuple type never chops, however long: a break there would
    // split the string the hole sits in.
    [Fact]
    public void A_Tuple_Type_In_A_Flat_Interpolation_Hole_Stays_On_Its_Line()
    {
        using var hole
            = SemanticContext.EnterFlatInterpolationHole();

        Assert
            .Equal(
                "(ShipmentEventType EventTypeOfTheShipment, NotificationKind NotificationKindOfTheShipment) name;",
                Render(
                    "(ShipmentEventType EventTypeOfTheShipment, NotificationKind NotificationKindOfTheShipment)"));
    }

    [Fact]
    public void A_Tuple_Type_That_Fits_Stays_On_Its_Line()
    {
        Assert
            .Equal(
                "(ShipmentEventType EventType, NotificationKind Notification)[] name;",
                Render(
                    "(ShipmentEventType  EventType,NotificationKind Notification)[]"));
    }

    [Fact]
    public void A_Tuple_Type_Too_Long_For_Its_Line_Puts_Each_Element_On_A_Line_Of_Its_Own()
    {
        Assert
            .Equal(
                "(\n    ShipmentEventType EventTypeOfTheShipment,\n    NotificationKind NotificationKindOfIt)[] name;",
                Render(
                    "(ShipmentEventType EventTypeOfTheShipment, NotificationKind NotificationKindOfIt)[]"));
    }

    [Fact]
    public void An_Element_Keeps_Its_Name_As_Written_And_An_Unnamed_Element_Is_Its_Type()
    {
        Assert
            .Equal(
                "(\n    ShipmentEventTypeWithALongName @class,\n    NotificationKindWithAnotherLongName)? name;",
                Render(
                    "(ShipmentEventTypeWithALongName @class, NotificationKindWithAnotherLongName)?"));
    }

    [Fact]
    public void An_Elements_List_Chops_Only_When_Its_Line_Still_Does_Not_Fit()
    {
        Assert
            .Equal(
                "(\n    IReadOnlyDictionary<\n        ShipmentEventTypeKey,\n"
                    + "        ShipmentEventTypeValueWithALongName> Events,\n"
                    + "    NotificationKind Notification) name;",
                Render(
                    "(IReadOnlyDictionary<ShipmentEventTypeKey, ShipmentEventTypeValueWithALongName> Events, NotificationKind Notification)"));
    }

    private string Render(
        string type)
        => _renderer
            .Render(
                new DocConcat(
                    [
                        TypeReferenceVisitor
                            .Build(
                                SyntaxFactory
                                    .ParseTypeName(
                                        type)),
                        new DocText(
                            " name;"),
                    ]));
}
