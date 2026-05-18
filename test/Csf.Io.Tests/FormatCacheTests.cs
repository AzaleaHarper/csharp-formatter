using System;
using System.IO;
using Csf.Io;
using Xunit;

namespace Csf.Io.Tests;

/// <summary>
/// Tests for <see cref="FormatCache"/> — the on-disk input→output format cache.
/// Design doc <c>docs/plans/</c>.
/// </summary>
public class FormatCacheTests
{
    [Fact]
    public void ComputeKey_Differs_On_Input_Text()
    {
        Assert.NotEqual(
            FormatCache.ComputeKey(
                "class C { }",
                useWorkspace: true),
            FormatCache.ComputeKey(
                "class D { }",
                useWorkspace: true));
    }

    [Fact]
    public void ComputeKey_Differs_On_Workspace_Mode()
    {
        Assert.NotEqual(
            FormatCache.ComputeKey(
                "class C { }",
                useWorkspace: true),
            FormatCache.ComputeKey(
                "class C { }",
                useWorkspace: false));
    }

    [Fact]
    public void ComputeKey_Is_A_40_Char_Hex_String()
    {
        var key = FormatCache.ComputeKey(
            "class C { }",
            useWorkspace: true);

        Assert.Equal(
            40,
            key
                .Length);

        Assert.All(
            key,
            character => Assert.Contains(character, "0123456789abcdef"));
    }

    [Fact]
    public void ComputeKey_Is_Stable_For_The_Same_Input()
    {
        Assert.Equal(
            FormatCache.ComputeKey(
                "class C { }",
                useWorkspace: true),
            FormatCache.ComputeKey(
                "class C { }",
                useWorkspace: true));
    }
}
