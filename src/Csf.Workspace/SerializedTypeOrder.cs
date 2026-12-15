using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using Csf.Layout.Rewriters;
using Csf.Workspace.Loading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Workspace;

/// <summary>
/// The types of the loaded workspace whose serialized member order a program can observe,
/// each with the reason, keyed as <see cref="MemberOrderKey"/> gives them. A serializer that
/// reflects over a type writes its properties and fields in declaration order, so the member
/// reorder (<see cref="WholeSetMemberReorder"/> and the per-file pass) keeps such a type's
/// serialized members in the order written.
/// </summary>
/// <remarks>
/// Seeds, found by binding each compilation: the type arguments and the argument types of a
/// call, a constructor or an attribute of a serializer (System.Text.Json, Newtonsoft.Json,
/// System.Xml.Serialization, System.Runtime.Serialization, System.Net.Http.Json, SignalR,
/// Cosmos, MessagePack, protobuf, CsvHelper, YamlDotNet, MongoDB's BSON, the message buses,
/// ASP.NET Core's <c>Results</c> and controller result helpers), the <c>typeof</c> operands of
/// such an attribute, the parameter and return types of a controller's or hub's public methods
/// and of a minimal API's handlers, and every type that carries a serializer's attribute
/// (<see cref="SerializedMemberOrder.MarkerOf"/>). Closure: the types of a serialized type's
/// serialized members, its base types and interfaces, and every workspace type that derives
/// from or implements a serialized type (a serializer handed a base type writes the runtime
/// type's members). A type whose serialized members all carry an explicit position
/// (<see cref="SerializedMemberOrder.HasExplicitOrder"/>) is traversed but not kept: its
/// serialized order no longer depends on the declaration. A type a serializer reaches only
/// through <c>object</c>, a type parameter or a project that did not load is not found; the
/// syntactic rule still covers the attributed ones.
/// </remarks>
public static class SerializedTypeOrder
{
    private static readonly ConditionalWeakTable<
        WorkspaceModel,
        IReadOnlyDictionary<string, string>>
            Cache
                = new();

    private static readonly ConditionalWeakTable<
        IReadOnlyDictionary<string, string>,
        string>
            Digests
                = new();

    // Namespaces (and their children) whose calls, constructors and attributes hand a type
    // to a serializer.
    private static readonly string[] SerializerNamespaces =
    [
        "System.Text.Json",
        "Newtonsoft.Json",
        "System.Xml.Serialization",
        "System.Runtime.Serialization",
        "System.Net.Http.Json",
        "Microsoft.AspNetCore.SignalR",
        "Microsoft.Azure.Cosmos",
        "MessagePack",
        "ProtoBuf",
        "Google.Protobuf",
        "CsvHelper",
        "YamlDotNet",
        "MongoDB.Bson",
        "ServiceStack",
        "Utf8Json",
        "SpanJson",
        "Jil",
        "MassTransit",
        "NServiceBus",
        "Rebus",
        "Azure.Messaging",
        "Confluent.Kafka",
    ];

    // A file is bound for calls, constructors and attributes only when its text can hold one.
    private static readonly string[] Prefilter =
    [
        "Json",
        "Serializ",
        "Xml",
        "DataContract",
        "DataMember",
        "Controller",
        "Hub",
        "Results",
        "Map",
        "Proto",
        "MessagePack",
        "Csv",
        "Yaml",
        "Bson",
        "Publish",
        "Send",
        "Produce",
        "Cosmos",
        "BinaryData",
    ];

    /// <summary>The kept types of <paramref name="workspaceModel"/>, computed afresh.</summary>
    public static IReadOnlyDictionary<string, string> Compute(
        WorkspaceModel workspaceModel)
    {
        ArgumentNullException
            .ThrowIfNull(
                workspaceModel);

        Analysis analysis
            = new();

        foreach (var projectCompilation in workspaceModel
                .Compilations)
        {
            analysis
                .Seed(
                    projectCompilation.Compilation);
        }

        return analysis
            .Close();
    }

    /// <summary>
    /// A digest of the kept keys for a cache key: empty when there are none.
    /// </summary>
    public static string Digest(
        IReadOnlyDictionary<string, string>? keptMemberOrderTypes)
        => keptMemberOrderTypes is null
            or
            {
                Count: 0
            }
            ? string.Empty
            : Digests
                .GetValue(
                    keptMemberOrderTypes,
                    static kept =>
                        Convert
                            .ToHexString(
                                SHA256
                                    .HashData(
                                        Encoding
                                            .UTF8
                                            .GetBytes(
                                                string
                                                    .Join(
                                                        '\n',
                                                        kept
                                                            .Keys
                                                            .Order(
                                                                StringComparer.Ordinal))))));

    /// <summary>
    /// The kept types of <paramref name="workspaceModel"/>, computed once per model, or null
    /// without a workspace.
    /// </summary>
    public static IReadOnlyDictionary<string, string>? For(
        WorkspaceModel? workspaceModel)
        => workspaceModel is null
            ? null
            : Cache
                .GetValue(
                    workspaceModel,
                    Compute);

    private static bool InSerializerNamespace(
        string ns)
        => SerializerNamespaces
            .Any(
                prefix =>
                    ns
                        .Equals(
                            prefix,
                            StringComparison.Ordinal)
                    || ns
                        .StartsWith(
                            $"{prefix}.",
                            StringComparison.Ordinal));

    private static string Where(
        SyntaxNode node)
    {
        var line
            = node.GetLocation().GetLineSpan().StartLinePosition.Line + 1;

        var file
            = Path
                .GetFileName(
                    node
                        .SyntaxTree
                        .FilePath);

        return file.Length == 0
            ? $"line {line}"
            : $"{file}:{line}";
    }

    private sealed class Analysis
    {
        // Types a serializer reaches, with the reason, as the binding and the closure find them.
        private readonly ConcurrentBag<(INamedTypeSymbol Type, string Reason)>
            _found
                = [];

        // Every type the workspace declares, for the derived-type closure.
        private readonly ConcurrentBag<INamedTypeSymbol> _declared
            = [];

        /// <summary>
        /// The kept types: everything found, closed over member types, bases, interfaces and
        /// derived types, minus the types whose serialized members all have explicit positions.
        /// </summary>
        public Dictionary<string, string> Close()
        {
            Dictionary<string, string> kept
                = new(
                    StringComparer.Ordinal);

            HashSet<string> serialized
                = new(
                    StringComparer.Ordinal);

            Queue<(INamedTypeSymbol Type, string Reason)> work
                = new();

            var declared
                = _declared
                    .GroupBy(
                        MemberOrderKey.Of,
                        StringComparer.Ordinal)
                    .OrderBy(
                        group => group.Key,
                        StringComparer.Ordinal)
                    .Select(
                        group =>
                            (
                                Key: group
                                    .Key,
                                Type: group
                                    .First(),
                                Bases: BaseKeys(
                                    group.First())))
                    .ToList();

            while (true)
            {
                if (work.Count == 0)
                {
                    // Each wave in a fixed order (the bag fills from parallel walks, and the
                    // closure refills it while a wave is processed), so a type found more than
                    // once keeps the same reason from run to run.
                    foreach (var found in Drained(_found))
                    {
                        work
                            .Enqueue(
                                found);
                    }
                }

                if (!work
                    .TryDequeue(
                        out var item))
                {
                    // Types that derive from or implement a serialized type: a serializer handed
                    // the base writes the runtime type's members.
                    var grew
                        = false;

                    foreach (var (key, type, bases) in declared)
                    {
                        if (serialized.Contains(key))
                        {
                            continue;
                        }

                        if (bases
                                .FirstOrDefault(
                                    serialized.Contains) is { } baseKey)
                        {
                            work
                                .Enqueue(
                                    (
                                        type,
                                        $"it derives from {ShortName(baseKey)}, which is serialized"));

                            grew
                                = true;
                        }
                    }

                    if (!grew)
                    {
                        break;
                    }

                    continue;
                }

                (
                    INamedTypeSymbol symbol,
                    string reason)
                    = item;

                var symbolKey
                    = MemberOrderKey
                        .Of(
                            symbol);

                if (!serialized
                    .Add(
                        symbolKey))
                {
                    continue;
                }

                if (!HasExplicitOrder(
                    symbol))
                {
                    kept[symbolKey]
                        = reason;
                }

                foreach (var member in symbol
                        .GetMembers())
                {
                    switch (member)
                    {
                        case IPropertySymbol { IsStatic: false, IsIndexer: false } property when IsSerialized(
                            property,
                            property
                                .ExplicitInterfaceImplementations
                                .Length):
                        {
                            Found(
                                property.Type,
                                $"it is the type of {symbol.Name}.{property.Name}, which is serialized");

                            break;
                        }
                        case IFieldSymbol { IsStatic: false, IsConst: false, IsImplicitlyDeclared: false } field
                            when IsSerialized(field, 0):
                        {
                            Found(
                                field.Type,
                                $"it is the type of {symbol.Name}.{field.Name}, which is serialized");

                            break;
                        }
                    }
                }

                if (symbol
                        .BaseType is
                    {
                        SpecialType: SpecialType.None
                    } baseType)
                {
                    Found(
                        baseType,
                        $"{symbol.Name}, which is serialized, derives from it");
                }

                foreach (var @interface in symbol
                        .Interfaces)
                {
                    Found(
                        @interface,
                        $"{symbol.Name}, which is serialized, implements it");
                }
            }

            return kept;
        }

        private static List<string> BaseKeys(
            INamedTypeSymbol type)
        {
            List<string> keys
                = [];

            for (
                var current
                    = type
                        .BaseType;
                current is
                {
                    SpecialType: SpecialType.None
                };
                current = current.BaseType)
            {
                keys
                    .Add(
                        MemberOrderKey
                            .Of(
                                current));
            }

            foreach (var @interface in type
                    .AllInterfaces)
            {
                keys
                    .Add(
                        MemberOrderKey
                            .Of(
                                @interface));
            }

            return keys;
        }

        // Everything in the bag, taken out, in key then reason order.
        private static List<(INamedTypeSymbol Type, string Reason)> Drained(
            ConcurrentBag<(INamedTypeSymbol Type, string Reason)> bag)
        {
            List<(INamedTypeSymbol Type, string Reason)> taken
                = [];

            while (bag.TryTake(out var found))
            {
                taken
                    .Add(
                        found);
            }

            return [
                ..taken
                    .OrderBy(
                        found => MemberOrderKey.Of(found.Type),
                        StringComparer.Ordinal)
                    .ThenBy(
                        found => found.Reason,
                        StringComparer.Ordinal)
            ];
        }

        private static string ShortName(
            string key)
        {
            var name
                = key[(key.LastIndexOfAny(['.', '+']) + 1)..];

            var arity
                = name
                    .IndexOf(
                        '`');

            return arity < 0
                ? name
                : name[..arity];
        }

        private static bool HasExplicitOrder(
            INamedTypeSymbol type)
            => SerializedMemberOrder
                .HasExplicitOrder(
                    type
                        .DeclaringSyntaxReferences
                        .Select(reference => reference.GetSyntax())
                        .OfType<TypeDeclarationSyntax>());

        private static bool IsSerialized(
            ISymbol member,
            int explicitImplementations)
        {
            if (explicitImplementations > 0)
            {
                return false;
            }

            var attributes
                = member
                    .GetAttributes()
                    .Select(
                        attribute =>
                            attribute
                                .AttributeClass
                                ?.Name
                            ?? string.Empty)
                    .ToList();

            if (attributes.Any(SerializedMemberOrder.IgnoresMember))
            {
                return false;
            }

            return attributes.Count > 0
                || member
                    .DeclaredAccessibility is Accessibility.Public
                        or Accessibility.Internal;
        }

        public void Seed(
            Compilation compilation)
        {
            Parallel
                .ForEach(
                    compilation.SyntaxTrees,
                    tree => SeedTree(compilation, tree));
        }

        private void SeedTree(
            Compilation compilation,
            SyntaxTree tree)
        {
            var root
                = tree
                    .GetRoot();

            var text
                = root
                    .ToFullString();

            var bindCalls
                = Prefilter
                    .Any(word => text.Contains(word, StringComparison.Ordinal));

            SemanticModel? model
                = null;

            SemanticModel Model()
                => model ??= compilation.GetSemanticModel(tree);

            foreach (var node in root
                    .DescendantNodes())
            {
                switch (node)
                {
                    case TypeDeclarationSyntax type:
                    {
                        SeedDeclaration(
                            Model(),
                            type);

                        break;
                    }
                    case InvocationExpressionSyntax invocation when bindCalls:
                    {
                        SeedInvocation(
                            Model(),
                            invocation);

                        break;
                    }
                    case BaseObjectCreationExpressionSyntax creation
                        when bindCalls:
                    {
                        SeedCreation(
                            Model(),
                            creation);

                        break;
                    }
                    case AttributeSyntax attribute when bindCalls:
                    {
                        SeedAttribute(
                            Model(),
                            attribute);

                        break;
                    }
                }
            }
        }

        private void SeedDeclaration(
            SemanticModel model,
            TypeDeclarationSyntax type)
        {
            if (model
                    .GetDeclaredSymbol(
                        type) is not { } symbol)
            {
                return;
            }

            _declared
                .Add(
                    symbol);

            if (SerializedMemberOrder
                    .MarkerOf(
                        type) is { } marker)
            {
                Found(
                    symbol,
                    $"it carries [{marker}]");
            }

            if (!IsEndpoint(
                symbol))
            {
                return;
            }

            foreach (var method in symbol
                    .GetMembers()
                    .OfType<IMethodSymbol>())
            {
                if (method is
                    {
                        IsStatic: false,
                        MethodKind: MethodKind.Ordinary,
                        DeclaredAccessibility: Accessibility.Public
                    })
                {
                    SeedSignature(
                        method,
                        $"{symbol.Name}.{method.Name} takes or returns it");
                }
            }
        }

        // A web endpoint whose public methods' parameters and results go over the wire.
        private static bool IsEndpoint(
            INamedTypeSymbol type)
        {
            for (
                var current
                    = type
                        .BaseType;
                current is not null;
                current = current.BaseType)
            {
                var ns
                    = current
                        .ContainingNamespace
                        ?.ToDisplayString()
                        ?? string.Empty;

                if (current.Name is "ControllerBase" or "Controller" && ns.StartsWith("Microsoft.AspNetCore.Mvc", StringComparison.Ordinal)
                    || current.Name == "ApiController" && ns.StartsWith("System.Web.Http", StringComparison.Ordinal)
                    || current.Name == "Controller" && ns.StartsWith("System.Web.Mvc", StringComparison.Ordinal)
                    || current.Name == "Hub" && ns.StartsWith("Microsoft.AspNetCore.SignalR", StringComparison.Ordinal))
                {
                    return true;
                }
            }

            return false;
        }

        private void SeedInvocation(
            SemanticModel model,
            InvocationExpressionSyntax invocation)
        {
            var info
                = model
                    .GetSymbolInfo(
                        invocation);

            if ((info
                    .Symbol
                    ?? info
                        .CandidateSymbols
                        .FirstOrDefault()) is not IMethodSymbol method
                || method.ContainingType is not { } owner)
            {
                return;
            }

            var ns
                = owner
                    .ContainingNamespace
                    ?.ToDisplayString()
                    ?? string.Empty;

            if (ns
                    .Equals(
                        "Microsoft.AspNetCore.Builder",
                        StringComparison.Ordinal)
                && method
                    .Name
                    .StartsWith(
                        "Map",
                        StringComparison.Ordinal))
            {
                foreach (var argument in invocation
                        .ArgumentList
                        .Arguments)
                {
                    if (model
                            .GetSymbolInfo(
                                argument.Expression)
                            .Symbol is IMethodSymbol handler)
                    {
                        SeedSignature(
                            handler,
                            $"a {method.Name} handler takes or returns it ({Where(invocation)})");
                    }
                }

                return;
            }

            var serializes
                = InSerializerNamespace(
                    ns)
                    || ns
                        .StartsWith(
                            "Microsoft.AspNetCore.Http",
                            StringComparison.Ordinal)
                        && owner
                            .Name is "Results"
                                or "TypedResults"
                                or "HttpResponseJsonExtensions"
                                or "HttpRequestJsonExtensions"
                    || ns
                        .StartsWith(
                            "Microsoft.AspNetCore.Mvc",
                            StringComparison.Ordinal)
                        && owner
                            .Name is "ControllerBase"
                                or "Controller"
                    || owner.Name == "BinaryData"
                        && method
                            .Name
                            .Contains(
                                "Json",
                                StringComparison.Ordinal);

            if (!serializes)
            {
                return;
            }

            var reason
                = $"{owner.ToDisplayString()}.{method.Name} reads it ({Where(invocation)})";

            foreach (var typeArgument in method
                    .TypeArguments)
            {
                Found(
                    typeArgument,
                    reason);
            }

            foreach (var argument in invocation
                    .ArgumentList
                    .Arguments)
            {
                SeedArgument(
                    model,
                    argument.Expression,
                    reason);
            }
        }

        // A handler's or an action's parameters and result are read from and written to the wire.
        private void SeedSignature(
            IMethodSymbol method,
            string reason)
        {
            foreach (var parameter in method
                    .Parameters)
            {
                Found(
                    parameter.Type,
                    reason);
            }

            Found(
                method.ReturnType,
                reason);
        }

        private void SeedCreation(
            SemanticModel model,
            BaseObjectCreationExpressionSyntax creation)
        {
            if (model
                    .GetSymbolInfo(
                        creation)
                    .Symbol is not IMethodSymbol constructor
                || constructor.ContainingType is not { } owner)
            {
                return;
            }

            var ns
                = owner
                    .ContainingNamespace
                    ?.ToDisplayString()
                    ?? string.Empty;

            if (!InSerializerNamespace(ns)
                && !(ns
                    .StartsWith(
                        "Microsoft.AspNetCore.Mvc",
                        StringComparison.Ordinal)
                    && owner
                        .Name
                        .EndsWith(
                            "Result",
                            StringComparison.Ordinal)))
            {
                return;
            }

            var reason
                = $"new {owner.ToDisplayString()} reads it ({Where(creation)})";

            foreach (var typeArgument in owner
                    .TypeArguments)
            {
                Found(
                    typeArgument,
                    reason);
            }

            foreach (var argument in creation
                    .ArgumentList
                    ?.Arguments
                    ?? default)
            {
                SeedArgument(
                    model,
                    argument.Expression,
                    reason);
            }
        }

        private void SeedArgument(
            SemanticModel model,
            ExpressionSyntax expression,
            string reason)
        {
            if (expression is TypeOfExpressionSyntax typeOf)
            {
                Found(
                    model
                        .GetTypeInfo(
                            typeOf.Type)
                        .Type,
                    reason);

                return;
            }

            var info
                = model
                    .GetTypeInfo(
                        expression);

            Found(
                info.Type,
                reason);

            Found(
                info.ConvertedType,
                reason);
        }

        private void SeedAttribute(
            SemanticModel model,
            AttributeSyntax attribute)
        {
            if (attribute.ArgumentList is null
                || model
                    .GetSymbolInfo(
                        attribute)
                    .Symbol is not IMethodSymbol constructor
                || constructor.ContainingType is not { } owner
                || !InSerializerNamespace(
                    owner
                        .ContainingNamespace
                        ?.ToDisplayString()
                        ?? string.Empty))
            {
                return;
            }

            foreach (var argument in attribute
                    .ArgumentList
                    .Arguments)
            {
                if (argument
                        .Expression is TypeOfExpressionSyntax typeOf)
                {
                    Found(
                        model
                            .GetTypeInfo(
                                typeOf.Type)
                            .Type,
                        $"[{owner.Name}] names it ({Where(attribute)})");
                }
            }
        }

        // Records a source-declared class, struct or interface, looking through arrays, tuples
        // and type arguments (List<T>, Task<T>, ActionResult<T>, Nullable<T> ...).
        private void Found(
            ITypeSymbol? type,
            string reason)
        {
            switch (type)
            {
                case IArrayTypeSymbol array:
                {
                    Found(
                        array.ElementType,
                        reason);

                    return;
                }
                case INamedTypeSymbol named:
                {
                    if (named.IsTupleType)
                    {
                        foreach (var element in named
                                .TupleElements)
                        {
                            Found(
                                element.Type,
                                reason);
                        }

                        return;
                    }

                    foreach (var typeArgument in named
                            .TypeArguments)
                    {
                        Found(
                            typeArgument,
                            reason);
                    }

                    if (named
                            .IsAnonymousType
                        || named.SpecialType != SpecialType.None
                        || named
                            .TypeKind is not (TypeKind.Class
                                or TypeKind.Struct
                                or TypeKind.Interface))
                    {
                        return;
                    }

                    var definition
                        = named
                            .OriginalDefinition;

                    if (definition
                        .Locations
                        .Any(location => location.IsInSource))
                    {
                        _found
                            .Add(
                                (
                                    definition,
                                    reason));
                    }

                    return;
                }
                default:
                {
                    return;
                }
            }
        }
    }
}
