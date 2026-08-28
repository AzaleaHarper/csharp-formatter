using Csf.Domain;
using Xunit;

namespace Csf.Render.Tests;

/// <summary>
/// White-box tests for <see cref="DocRenderer.IndentStringFor"/> — the per-renderer
/// indent-string cache that replaces the prior static <c>RenderState.IndentString</c>
/// allocation. Verifies the cache HITS at the resolved (style, width) of each
/// renderer instance (including non-default widths, the v2 motivation), grows
/// safely beyond its initial capacity, and preserves identity of pre-existing
/// entries across growth.
/// </summary>
public class DocRendererIndentCacheTests
{
    [Fact]
    public void Different_Renderer_Instances_Have_Independent_Caches()
    {
        // Each renderer owns its own cache, tied to its resolved config. Two
        // renderers at the same width may produce equal CONTENTS but, having been
        // built independently, must not be required to share string instances.
        // (This documents that the cache is per-instance, NOT a global static.)
        DocRenderer first
            = new();

        DocRenderer second
            = new();

        var firstIndent
            = first
                .IndentStringFor(
                    3);

        var secondIndent
            = second
                .IndentStringFor(
                    3);

        Assert
            .Equal(
                firstIndent,
                secondIndent);
        // Reference equality NOT guaranteed across instances — that's the design.

    }

    [Fact]
    public void IndentStringFor_Cache_Growth_Preserves_Identity_Of_Earlier_Entries()
    {
        // Critical invariant: when the cache grows to accommodate a deep level, the
        // identity of every PRE-EXISTING entry must be preserved. Array.Resize copies
        // the prior references in place, but the test pins it so a refactor cannot
        // accidentally swap to a "fresh-rebuild" strategy that breaks identity.
        DocRenderer docRenderer
            = new();

        var earlyEntry
            = docRenderer
                .IndentStringFor(
                    5);

        // Force a growth past 5.
        var deepEntry
            = docRenderer
                .IndentStringFor(
                    30);

        var earlyEntryAfterGrowth
            = docRenderer
                .IndentStringFor(
                    5);

        Assert
            .Same(
                earlyEntry,
                earlyEntryAfterGrowth);

        Assert
            .Equal(
                new string(
                    ' ',
                    120),
                deepEntry);
    }

    [Fact]
    public void IndentStringFor_Clamps_Negative_Level_To_Zero()
    {
        // Defensive: existing behaviour clamps negative levels to 0. The cache must
        // preserve that — never throw, always return empty for a negative input.
        DocRenderer docRenderer
            = new();

        var indent
            = docRenderer
                .IndentStringFor(
                    -3);

        Assert
            .Equal(
                string.Empty,
                indent);
    }

    [Fact]
    public void IndentStringFor_Grows_The_Cache_For_Levels_Beyond_Initial_Capacity()
    {
        // Initial cache covers levels 0..15. Asking for level 30 must grow the
        // backing array; a second call at level 30 then hits the grown cache.
        DocRenderer docRenderer
            = new();

        var first
            = docRenderer
                .IndentStringFor(
                    30);

        var second
            = docRenderer
                .IndentStringFor(
                    30);

        Assert
            .Same(
                first,
                second);

        Assert
            .Equal(
                new string(
                    ' ',
                    120),
                first);
    }

    [Fact]
    public void IndentStringFor_Returns_Correct_Content_For_High_Level_After_Growth()
    {
        DocRenderer docRenderer
            = new();

        var indent
            = docRenderer
                .IndentStringFor(
                    30);

        Assert
            .Equal(
                new string(
                    ' ',
                    120),
                indent);
    }

    [Fact]
    public void IndentStringFor_Returns_Correct_Content_For_Non_Default_Width()
    {
        // Content-correctness when the cache does fire on a non-default width.
        DocRenderer docRenderer
            = new(
                indentWidth: 2);

        var indent
            = docRenderer
                .IndentStringFor(
                    4);

        Assert
            .Equal(
                new string(
                    ' ',
                    8),
                indent);
    }

    [Fact]
    public void IndentStringFor_Returns_Correct_Content_For_Tab()
    {
        DocRenderer docRenderer
            = new(
                indentStyle: IndentStyle.Tab);

        var indent
            = docRenderer
                .IndentStringFor(
                    5);

        Assert
            .Equal(
                new string(
                    '\t',
                    5),
                indent);
    }

    [Fact]
    public void IndentStringFor_Returns_Same_Instance_At_Level_Zero()
    {
        // Level 0 → empty string. Both calls return the same instance (in .NET,
        // `new string(' ', 0)` is the interned String.Empty — natural identity).
        DocRenderer docRenderer
            = new();

        var first
            = docRenderer
                .IndentStringFor(
                    0);

        var second
            = docRenderer
                .IndentStringFor(
                    0);

        Assert
            .Same(
                first,
                second);

        Assert
            .Equal(
                string.Empty,
                first);
    }

    [Fact]
    public void IndentStringFor_Returns_Same_Instance_For_Repeated_Calls_At_Default()
    {
        // Default config: 4-space indent. Two calls at the same level must return the
        // exact same string instance — the whole point of the cache.
        DocRenderer docRenderer
            = new();

        var first
            = docRenderer
                .IndentStringFor(
                    3);

        var second
            = docRenderer
                .IndentStringFor(
                    3);

        Assert
            .Same(
                first,
                second);

        Assert
            .Equal(
                new string(
                    ' ',
                    12),
                first);
    }

    [Fact]
    public void IndentStringFor_Returns_Same_Instance_For_Repeated_Calls_At_Non_Default_Width()
    {
        // The v2 design's specific motivation: a repo configured with indent_size = 2
        // (via .editorconfig) ALSO gets a cached indent — not just the default width.
        // This is the case the v1 (global-static, hardcoded-width-4) design missed.
        DocRenderer docRenderer
            = new(
                indentWidth: 2);

        var first
            = docRenderer
                .IndentStringFor(
                    3);

        var second
            = docRenderer
                .IndentStringFor(
                    3);

        Assert
            .Same(
                first,
                second);

        Assert
            .Equal(
                new string(
                    ' ',
                    6),
                first);
    }

    [Fact]
    public void IndentStringFor_Returns_Same_Instance_For_Repeated_Tab_Calls()
    {
        // Tab indent: indentWidth is irrelevant (one tab per level). Cache hits on
        // (Tab, level) regardless of the width passed.
        DocRenderer docRenderer
            = new(
                indentStyle: IndentStyle.Tab);

        var first
            = docRenderer
                .IndentStringFor(
                    5);

        var second
            = docRenderer
                .IndentStringFor(
                    5);

        Assert
            .Same(
                first,
                second);

        Assert
            .Equal(
                new string(
                    '\t',
                    5),
                first);
    }
}
