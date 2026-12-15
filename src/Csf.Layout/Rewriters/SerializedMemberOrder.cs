using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Rewriters;

/// <summary>
/// What a type's syntax says about its serialized member order. A serializer that reflects
/// over a type writes its properties and fields in declaration order, so sorting them changes
/// the JSON, XML or CSV a program produces, and every test that compares it. The member
/// reorder keeps the serialized members of such a type in the order written: a type that
/// carries a serializer's attribute (<see cref="MarkerOf"/>), or one the loaded workspace
/// shows a serializer reading (<c>Csf.Workspace.SerializedTypeOrder</c>, handed over keyed by
/// <see cref="MemberOrderKey"/>). A type whose every serialized member has an explicit
/// position (<c>[JsonPropertyOrder(n)]</c>, <c>[JsonProperty(Order = n)]</c>,
/// <c>[DataMember(Order = n)]</c>, <c>[XmlElement(Order = n)]</c>, <c>[Key(n)]</c>,
/// <c>[ProtoMember(n)]</c>, <c>[Index(n)]</c>) sorts like any other: its serialized order no
/// longer depends on the declaration.
/// </summary>
public static class SerializedMemberOrder
{
    // On a type: a serializer reflects over it. Not [Serializable]: the formatters that need
    // it write members by name. Not [JsonConverter]: a converter writes what its code says.
    private static readonly HashSet<string> TypeMarkers
        = new(
            StringComparer.Ordinal)
        {
            "DataContract",
            "XmlRoot",
            "XmlType",
            "JsonObject",
            "JsonDerivedType",
            "JsonPolymorphic",
            "MessagePackObject",
            "ProtoContract",
            "BsonIgnoreExtraElements",
            "BsonDiscriminator",
            "YamlSerializable",
        };

    // On a member: a serializer reads it by name or position.
    private static readonly HashSet<string> MemberMarkers
        = new(
            StringComparer.Ordinal)
        {
            "DataMember",
            "JsonProperty",
            "JsonPropertyName",
            "JsonPropertyOrder",
            "JsonInclude",
            "JsonExtensionData",
            "JsonConverter",
            "JsonRequired",
            "XmlElement",
            "XmlAttribute",
            "XmlArray",
            "XmlArrayItem",
            "XmlText",
            "XmlAnyElement",
            "ProtoMember",
            "BsonElement",
            "BsonId",
            "BsonRepresentation",
            "YamlMember",
            "Index",
        };

    // On a member: the serializer leaves it out, so it needs no position.
    private static readonly HashSet<string> IgnoreMarkers
        = new(
            StringComparer.Ordinal)
        {
            "IgnoreDataMember",
            "JsonIgnore",
            "XmlIgnore",
            "IgnoreMember",
            "BsonIgnore",
            "YamlIgnore",
            "NonSerialized",
        };

    // Attributes whose `Order = n` named argument places the member.
    private static readonly HashSet<string> OrderByNamedArgument
        = new(
            StringComparer.Ordinal)
        {
            "JsonProperty",
            "DataMember",
            "XmlElement",
            "XmlArray",
            "XmlAnyElement",
            "YamlMember",
            "BsonElement",
        };

    // Attributes whose first, positional argument places the member.
    private static readonly HashSet<string> OrderByFirstArgument
        = new(
            StringComparer.Ordinal)
        {
            "JsonPropertyOrder",
            "ProtoMember",
            "Key",
            "Index",
        };

    /// <summary>
    /// Whether every serialized member across <paramref name="parts"/> of one type has an
    /// explicit position, and there is at least one: its serialized order then does not depend
    /// on the declaration.
    /// </summary>
    public static bool HasExplicitOrder(
        IEnumerable<TypeDeclarationSyntax> parts)
    {
        ArgumentNullException
            .ThrowIfNull(
                parts);

        var any
            = false;

        foreach (var member in parts
                .SelectMany(part => part.Members)
                .Where(
                    IsSerializedMember))
        {
            if (!member
                .AttributeLists
                .SelectMany(list => list.Attributes)
                .Any(
                    HasOrder))
            {
                return false;
            }

            any
                = true;
        }

        return any;
    }

    private static bool HasOrder(
        AttributeSyntax attribute)
    {
        var name
            = SimpleName(
                attribute);

        var arguments
            = attribute
                .ArgumentList
                ?.Arguments
                ?? default;

        if (OrderByFirstArgument.Contains(name))
        {
            return arguments.Count > 0
                && arguments[0]
                    .NameEquals is null
                && arguments[0]
                    .NameColon is null
                && arguments[0]
                    .Expression is LiteralExpressionSyntax literal
                && literal
                    .IsKind(
                        SyntaxKind.NumericLiteralExpression);
        }

        return OrderByNamedArgument
            .Contains(
                name)
            && arguments
                .Any(
                    argument =>
                        argument
                            .NameEquals
                            ?.Name
                            .Identifier
                            .ValueText
                            == "Order");
    }

    /// <summary>
    /// Whether an attribute of this class name (with or without the <c>Attribute</c> suffix)
    /// tells a serializer to leave the member out.
    /// </summary>
    public static bool IgnoresMember(
        string attributeClassName)
    {
        ArgumentNullException
            .ThrowIfNull(
                attributeClassName);

        return IgnoreMarkers
            .Contains(
                StripSuffix(
                    attributeClassName));
    }

    /// <summary>
    /// A member a serializer that reflects over the type writes: an instance property or field
    /// that is public or internal (or declared by an interface), or one a serializer's attribute
    /// names; never one an attribute tells the serializer to skip, a constant, an indexer or an
    /// explicit interface implementation.
    /// </summary>
    public static bool IsSerializedMember(
        MemberDeclarationSyntax member)
    {
        ArgumentNullException
            .ThrowIfNull(
                member);

        switch (member)
        {
            case PropertyDeclarationSyntax property:
            {
                if (property
                        .ExplicitInterfaceSpecifier is not null)
                {
                    return false;
                }

                break;
            }
            case FieldDeclarationSyntax field:
            {
                if (field.Modifiers.Any(SyntaxKind.ConstKeyword))
                {
                    return false;
                }

                break;
            }
            default:
            {
                return false;
            }
        }

        if (member.Modifiers.Any(SyntaxKind.StaticKeyword))
        {
            return false;
        }

        var names
            = member
                .AttributeLists
                .SelectMany(list => list.Attributes)
                .Select(
                    attribute =>
                        (
                            Name: SimpleName(
                                attribute),
                            Attribute: attribute))
                .ToList();

        if (names.Any(named => IgnoreMarkers.Contains(named.Name)))
        {
            return false;
        }

        return names
            .Any(named => IsMemberMarker(named.Attribute, named.Name))
            || member
                .Modifiers
                .Any(
                    SyntaxKind.PublicKeyword)
            || member
                .Modifiers
                .Any(
                    SyntaxKind.InternalKeyword)
            || member.Parent is InterfaceDeclarationSyntax;
    }

    /// <summary>
    /// Whether the serialized members of <paramref name="type"/> keep the order written, and
    /// why: the loaded workspace said so (<paramref name="keptMemberOrderTypes"/> holds its
    /// <see cref="MemberOrderKey"/> with the reason), or it carries a serializer's attribute
    /// and its serialized members have no explicit positions.
    /// </summary>
    public static bool KeepsWrittenOrder(
        TypeDeclarationSyntax type,
        IReadOnlyDictionary<string, string>? keptMemberOrderTypes,
        out string reason)
    {
        ArgumentNullException
            .ThrowIfNull(
                type);

        if (keptMemberOrderTypes is not null
            && keptMemberOrderTypes
                .TryGetValue(
                    MemberOrderKey
                        .Of(
                            type),
                    out var known))
        {
            reason
                = known;

            return true;
        }

        if (MarkerOf(type) is { } marker
            && !HasExplicitOrder(
                [
                    type
                ]))
        {
            reason
                = $"it carries [{marker}]";

            return true;
        }

        reason
            = string.Empty;

        return false;
    }

    /// <summary>
    /// The first serializer attribute on <paramref name="type"/> or on one of its instance
    /// properties or fields, by its class name without the suffix, or null when there is none.
    /// </summary>
    public static string? MarkerOf(
        TypeDeclarationSyntax type)
    {
        ArgumentNullException
            .ThrowIfNull(
                type);

        foreach (var attribute in type
                .AttributeLists
                .SelectMany(list => list.Attributes))
        {
            var name
                = SimpleName(
                    attribute);

            if (TypeMarkers.Contains(name))
            {
                return name;
            }
        }

        foreach (var member in type
                .Members)
        {
            if (member is not (PropertyDeclarationSyntax
                    or FieldDeclarationSyntax)
                || member
                    .Modifiers
                    .Any(
                        SyntaxKind.StaticKeyword)
                || member
                    .Modifiers
                    .Any(
                        SyntaxKind.ConstKeyword))
            {
                continue;
            }

            foreach (var attribute in member
                    .AttributeLists
                    .SelectMany(list => list.Attributes))
            {
                var name
                    = SimpleName(
                        attribute);

                if (IsMemberMarker(attribute, name)
                    || IgnoreMarkers
                        .Contains(
                            name))
                {
                    return name;
                }
            }
        }

        return null;
    }

    // The attribute's class name as written, without a namespace or the Attribute suffix.
    private static string SimpleName(
        AttributeSyntax attribute)
        => StripSuffix(attribute.Name switch
        {
            QualifiedNameSyntax qualified => qualified.Right.Identifier.ValueText,
            AliasQualifiedNameSyntax alias => alias.Name.Identifier.ValueText,
            SimpleNameSyntax simple => simple.Identifier.ValueText,
            _ => attribute.Name.ToString(),
        });

    private static string StripSuffix(
        string name)
        => name
            .EndsWith(
                "Attribute",
                StringComparison.Ordinal)
            && name.Length > "Attribute".Length
            ? name[..^"Attribute".Length]
            : name;

    // [Key] is also Entity Framework's primary-key marker, with no argument; MessagePack's
    // [Key(0)] / [Key("name")] always has one.
    private static bool IsMemberMarker(
        AttributeSyntax attribute,
        string name)
        => name == "Key"
            ? attribute
                .ArgumentList is
            {
                Arguments.Count: > 0
            }
            : MemberMarkers
                .Contains(
                    name);
}
