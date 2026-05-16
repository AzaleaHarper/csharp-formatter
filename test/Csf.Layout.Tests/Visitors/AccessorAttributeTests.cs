using Csf.Layout;
using Csf.Render;
using Xunit;

namespace Csf.Layout.Tests.Visitors;

public sealed class AccessorAttributeTests
{
    [Fact]
    public void Renders_Attribute_On_Property_Accessor()
    {
        const string source = """
            class C
            {
                public int X { [System.Obsolete] get; set; }
            }
            """;
        string formatted = new DocRenderer().Render(CSharpDocBuilder.BuildFromSource(source));
        Assert.Contains("[System.Obsolete]", formatted);
        Assert.Contains("get;", formatted);
        Assert.Contains("set;", formatted);
    }
}
