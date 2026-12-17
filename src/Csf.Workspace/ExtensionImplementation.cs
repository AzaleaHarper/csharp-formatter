using Microsoft.CodeAnalysis;

namespace Csf.Workspace;

/// <summary>
/// Maps the static method the compiler emits for a C# 14 extension-block member back to
/// the member it implements. A static-form call (<c>Exts.Pick(receiver, …)</c> or
/// <c>Exts.get_Item(receiver, …)</c>) binds that implementation, which has no link back.
/// </summary>
internal static class ExtensionImplementation
{
    /// <summary>
    /// The extension-block method or accessor <paramref name="method"/> implements, or
    /// null when it is not an extension-block implementation.
    /// </summary>
    public static IMethodSymbol? DeclaredMemberOf(
        IMethodSymbol method)
    {
        if (!method
            .IsImplicitlyDeclared
            || method
                .ContainingType is not { } containingType)
        {
            return null;
        }

        return containingType
            .GetTypeMembers()
            .Where(
                type => type
                    .IsExtension)
            .SelectMany(
                extensionBlock => extensionBlock
                    .GetMembers())
            .SelectMany(
                MethodsOf)
            .FirstOrDefault(
                declared => SymbolEqualityComparer
                    .Default
                    .Equals(
                        declared
                            .AssociatedExtensionImplementation
                            ?.OriginalDefinition,
                        method
                            .OriginalDefinition));
    }

    private static IEnumerable<IMethodSymbol> MethodsOf(
        ISymbol member)
        => member switch
        {
            IMethodSymbol method => [
                method
            ],
            IPropertySymbol property => new[]
            {
                property
                    .GetMethod,
                property
                    .SetMethod,
            }
                .OfType<IMethodSymbol>(),
            _ => [],
        };

    /// <summary>
    /// The declared member's permutation widened for its implementation, whose leading
    /// parameter is the receiver.
    /// </summary>
    public static int[] ReceiverFirst(
        int[] permutation)
        => [
            0,
            ..permutation
                .Select(
                    newIndex => newIndex + 1)
        ];
}
