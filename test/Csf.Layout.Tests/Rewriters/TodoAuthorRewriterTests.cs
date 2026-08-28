using Csf.Layout.Rewriters;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Csf.Layout.Tests.Rewriters;

/// <summary>
/// Tests for <see cref="TodoAuthorRewriter"/> — inserts a <c>(@handle)</c> author
/// tag after an untagged TODO-family marker, using the supplied
/// <c>line → handle?</c> map. Spec § 4.12 (author-tagging clause); design doc
/// <c>docs/todo-author-tagging.md</c>.
/// </summary>
public class TodoAuthorRewriterTests
{
    [Theory]
    [InlineData("FIXME")]
    [InlineData("HACK")]
    [InlineData("XXX")]
    public void All_Marker_Kinds_Are_Tagged(
        string marker)
    {
        var source
            = $"class C\n{{\n    // {marker}: x\n}}\n";

        var result
            = Rewrite(
                new Dictionary<int, string?>
                {
                    [3] = "azalea"
                },
                source);

        Assert
            .Contains(
                $"// {marker}(@azalea): x",
                result);
    }

    private static string Rewrite(
        IReadOnlyDictionary<int, string?> blame,
        string source)
    {
        var compilationUnitSyntax
            = (CompilationUnitSyntax)CSharpSyntaxTree
                .ParseText(
                    source)
                .GetRoot();

        return new TodoAuthorRewriter(
            blame)
            .Visit(
                compilationUnitSyntax)
            .ToFullString();
    }

    [Fact]
    public void Already_Tagged_Marker_Is_Untouched()
    {
        var source
            = "class C\n{\n    // TODO(@someone): fix it\n}\n";

        var result
            = Rewrite(
                new Dictionary<int, string?>
                {
                    [3] = "azalea"
                },
                source);

        Assert
            .Contains(
                "// TODO(@someone): fix it",
                result);

        Assert
            .DoesNotContain(
                "@azalea",
                result);
    }

    [Fact]
    public void Block_Comment_Marker_Is_Tagged()
    {
        var source
            = "class C\n{\n    /* TODO: in a block */\n}\n";

        var result
            = Rewrite(
                new Dictionary<int, string?>
                {
                    [3] = "azalea"
                },
                source);

        Assert
            .Contains(
                "/* TODO(@azalea): in a block */",
                result);
    }

    [Fact]
    public void Doc_Comment_Marker_Is_Tagged()
    {
        var source
            = "class C\n{\n    /// TODO: document this\n    void M()\n    {\n    }\n}\n";

        var result
            = Rewrite(
                new Dictionary<int, string?>
                {
                    [3] = "azalea"
                },
                source);

        Assert
            .Contains(
                "/// TODO(@azalea): document this",
                result);
    }

    [Fact]
    public void Marker_With_A_Non_Author_Parenthetical_Is_Untouched()
    {
        // `(Task 20)` is an existing annotation, not an author tag — leave it.
        var source
            = "class C\n{\n    // TODO(Task 20): later\n}\n";

        var result
            = Rewrite(
                new Dictionary<int, string?>
                {
                    [3] = "azalea"
                },
                source);

        Assert
            .Contains(
                "// TODO(Task 20): later",
                result);

        Assert
            .DoesNotContain(
                "(@",
                result);
    }

    [Fact]
    public void Marker_Without_Colon_Or_Paren_Is_Not_Tagged()
    {
        // "TODO" used as an ordinary word — no `:` or `(` follows, so it is
        // not a task and must not be tagged.
        var source
            = "class C\n{\n    // TODO author tagging is a feature\n}\n";

        var result
            = Rewrite(
                new Dictionary<int, string?>
                {
                    [3] = "azalea"
                },
                source);

        Assert
            .Contains(
                "// TODO author tagging is a feature",
                result);

        Assert
            .DoesNotContain(
                "(@",
                result);
    }

    [Fact]
    public void Non_Marker_Comment_Is_Untouched()
    {
        // "todos" must not match as a marker (word-boundary rule).
        var source
            = "class C\n{\n    // todos are fun\n}\n";

        var result
            = Rewrite(
                new Dictionary<int, string?>
                {
                    [3] = "azalea"
                },
                source);

        Assert
            .Contains(
                "// todos are fun",
                result);

        Assert
            .DoesNotContain(
                "(@",
                result);
    }

    [Fact]
    public void Uncommitted_Line_Null_Handle_Is_Untouched()
    {
        var source
            = "class C\n{\n    // TODO: fix it\n}\n";

        var result
            = Rewrite(
                new Dictionary<int, string?>
                {
                    [3] = null
                },
                source);

        Assert
            .Contains(
                "// TODO: fix it",
                result);

        Assert
            .DoesNotContain(
                "(@",
                result);
    }

    [Fact]
    public void Untagged_Marker_Gains_Handle()
    {
        // The `// TODO` comment is on line 3 (1-based).
        var source
            = "class C\n{\n    // TODO: fix it\n}\n";

        var result
            = Rewrite(
                new Dictionary<int, string?>
                {
                    [3] = "azalea"
                },
                source);

        Assert
            .Contains(
                "// TODO(@azalea): fix it",
                result);
    }
}
