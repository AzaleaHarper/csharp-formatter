using Csf.Render;
using Xunit;

namespace Csf.Layout.Tests.Visitors;

/// <summary>
/// Plan 4 / Task 5. Explicitly-implemented interface members qualify the member name
/// with the interface (<c>void IDisposable.Dispose()</c>, <c>string IPolicy.Name</c>).
/// The member visitors built the header from the identifier only, dropping the
/// <c>ExplicitInterfaceSpecifier</c> — silently turning the interface implementation
/// into an ordinary member and failing the round-trip check on 9 corpus files. Each
/// fact formats a snippet and asserts the qualifier survives, across methods,
/// properties, indexers and events.
/// </summary>
public sealed class ExplicitInterfaceMemberTests
{
    [Theory]
    [InlineData(
        "class C : System.IDisposable { void System.IDisposable.Dispose() { } }",
        "System.IDisposable.Dispose")]
    [InlineData(
        """interface IPolicy { string Name { get; } } class P : IPolicy { string IPolicy.Name => "x"; }""",
        "IPolicy.Name")]
    [InlineData(
        $"interface IBag {{ int this[int i] {{ get; }} }} class B : IBag {{ int IBag.this[int i] => i; }}",
        "IBag.this")]
    [InlineData(
        $"interface ISink {{ event System.Action Done; }} class S : ISink {{ event System.Action ISink.Done {{ add {{ }} remove {{ }} }} }}",
        "ISink.Done")]
    public void Explicit_Interface_Specifier_Is_Rendered(
        string source,
        string expectedQualifier)
    {
        var formatted
            = new DocRenderer()
                .Render(
                    CSharpDocBuilder
                        .BuildFromSource(
                            source));

        Assert
            .Contains(
                expectedQualifier,
                formatted);
    }
}
