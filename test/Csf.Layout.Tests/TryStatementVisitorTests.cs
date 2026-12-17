using Csf.Render;
using Xunit;

namespace Csf.Layout.Tests;

/// <summary>
/// <see cref="Visitors.TryStatementVisitor"/> through <see cref="CSharpDocBuilder.BuildFromSource"/>:
/// each <c>try</c>/<c>catch</c>/<c>finally</c> keyword on its own line above an Allman body (spec § 5).
/// </summary>
public class TryStatementVisitorTests
{
    private readonly DocRenderer _renderer
        = new();

    [Fact]
    public void Catch_With_When_Filter_Puts_When_On_Own_Line()
    {
        // The `when (expr)` filter goes below `catch (...)`, at the catch's indent.
        var source
            = """public class C { public void M() { try { A(); } catch (System.Exception ex) when (ex.InnerException != null) { B(); } } }""";

        Assert.Equal(
            "public class C\n{\n    public void M()\n    {\n        try\n        {\n            A();\n        }\n        catch (System.Exception ex)\n        when (ex.InnerException != null)\n        {\n            B();\n        }\n    }\n}\n",
            Render(
                source));
    }

    [Fact]
    public void Multi_Catch_With_Finally_Renders()
    {
        var source
            = """public class C { public void M() { try { DoIt(); } catch (System.ArgumentException ex) { HandleArg(ex); } catch (System.Exception ex) { HandleAny(ex); } finally { Cleanup(); } } }""";

        Assert.Equal(
            "public class C\n{\n    public void M()\n    {\n        try\n        {\n            DoIt();\n        }\n        catch (System.ArgumentException ex)\n        {\n            HandleArg(\n                ex);\n        }\n        catch (System.Exception ex)\n        {\n            HandleAny(\n                ex);\n        }\n        finally\n        {\n            Cleanup();\n        }\n    }\n}\n",
            Render(
                source));
    }

    [Fact]
    public void Nested_Try_Inside_Try_Indents()
    {
        var source
            = """public class C { public void M() { try { try { A(); } catch { B(); } } catch { C(); } } }""";

        Assert.Equal(
            "public class C\n{\n    public void M()\n    {\n        try\n        {\n            try\n            {\n                A();\n            }\n            catch\n            {\n                B();\n            }\n        }\n        catch\n        {\n            C();\n        }\n    }\n}\n",
            Render(
                source));
    }

    [Fact]
    public void Try_Catch_Without_Declaration_Renders()
    {
        var source
            = """public class C { public void M() { try { A(); } catch { B(); } } }""";

        Assert.Equal(
            "public class C\n{\n    public void M()\n    {\n        try\n        {\n            A();\n        }\n        catch\n        {\n            B();\n        }\n    }\n}\n",
            Render(
                source));
    }

    [Fact]
    public void Try_Finally_Only_Renders()
    {
        var source
            = """public class C { public void M() { try { A(); } finally { B(); } } }""";

        Assert.Equal(
            "public class C\n{\n    public void M()\n    {\n        try\n        {\n            A();\n        }\n        finally\n        {\n            B();\n        }\n    }\n}\n",
            Render(
                source));
    }

    [Fact]
    public void Try_With_Single_Catch_Renders_Allman()
    {
        // Spec § 5: `catch` on its own line, not `} catch (T ex) {`.
        var source
            = """public class C { public void M() { try { A(); } catch (System.Exception ex) { B(); } } }""";

        Assert.Equal(
            "public class C\n{\n    public void M()\n    {\n        try\n        {\n            A();\n        }\n        catch (System.Exception ex)\n        {\n            B();\n        }\n    }\n}\n",
            Render(
                source));
    }

    private string Render(
        string source)
        => _renderer
            .Render(
                CSharpDocBuilder.BuildFromSource(
                    source));
}
