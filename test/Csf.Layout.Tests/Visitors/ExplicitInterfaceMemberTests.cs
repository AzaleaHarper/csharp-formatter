using Csf.Render;
using Xunit;

namespace Csf.Layout.Tests.Visitors;

/// <summary>
/// Explicitly implemented interface members keep their interface qualifier
/// (<c>void IDisposable.Dispose()</c>, <c>string IPolicy.Name</c>) across methods, properties, indexers
/// and events; without it the implementation becomes an ordinary member and the round-trip check
/// refuses the file.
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
                    CSharpDocBuilder.BuildFromSource(
                        source));

        Assert.Contains(
            expectedQualifier,
            formatted);
    }
}
