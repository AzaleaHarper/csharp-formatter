using Xunit;

namespace Csf.Workspace.Tests;

public class WorkspaceFingerprintTests
{
    [Fact]
    public void Compute_Differs_When_A_Files_Path_Changes()
    {
        // Path is part of the hash — renaming a file (same content, different path)
        // changes the fingerprint, because the workspace's symbol table is keyed on path.
        var atPath1
            = new[]
            {
                new WorkspaceFingerprint.FileEntry(
                    Path: "a.cs",
                    Source: "class A {}"),
            };

        var atPath2
            = new[]
            {
                new WorkspaceFingerprint.FileEntry(
                    Path: "renamed.cs",
                    Source: "class A {}"),
            };

        Assert
            .NotEqual(
                WorkspaceFingerprint
                    .Compute(
                        atPath1),
                WorkspaceFingerprint
                    .Compute(
                        atPath2));
    }

    [Fact]
    public void Compute_Differs_When_Any_Files_Content_Changes()
    {
        // A single-byte change to any file's content must change the fingerprint —
        // that is the entire point: a sibling edit invalidates a CrossFile cache hit.
        var before
            = new[]
            {
                new WorkspaceFingerprint.FileEntry(
                    Path: "a.cs",
                    Source: "class A {}"),
                new WorkspaceFingerprint.FileEntry(
                    Path: "b.cs",
                    Source: "class B {}"),
            };

        var after
            = new[]
            {
                new WorkspaceFingerprint.FileEntry(
                    Path: "a.cs",
                    Source: "class A {}"),
                new WorkspaceFingerprint.FileEntry(
                    Path: "b.cs",
                    Source: "class B { }"), // one extra space
            };

        Assert
            .NotEqual(
                WorkspaceFingerprint
                    .Compute(
                        before),
                WorkspaceFingerprint
                    .Compute(
                        after));
    }

    [Fact]
    public void Compute_Is_Order_Independent()
    {
        // Sorted by path internally — two callers feeding the same files in different
        // path orders must hash to the same value. This is what makes the fingerprint
        // stable across parallel pre-pass setups (file enumeration order is OS-dependent).
        var ascending
            = new[]
            {
                new WorkspaceFingerprint.FileEntry(
                    Path: "a.cs",
                    Source: "class A {}"),
                new WorkspaceFingerprint.FileEntry(
                    Path: "b.cs",
                    Source: "class B {}"),
            };

        var descending
            = new[]
            {
                new WorkspaceFingerprint.FileEntry(
                    Path: "b.cs",
                    Source: "class B {}"),
                new WorkspaceFingerprint.FileEntry(
                    Path: "a.cs",
                    Source: "class A {}"),
            };

        Assert
            .Equal(
                WorkspaceFingerprint
                    .Compute(
                        ascending),
                WorkspaceFingerprint
                    .Compute(
                        descending));
    }

    [Fact]
    public void Compute_Of_Empty_Set_Returns_A_Stable_Known_Value()
    {
        // An empty workspace still has a well-defined fingerprint — the SHA1 of an
        // empty byte sequence ("da39a3ee..."). Stable means callers can short-circuit.
        var fingerprint
            = WorkspaceFingerprint
                .Compute(
                    System
                        .Array
                        .Empty<WorkspaceFingerprint.FileEntry>());

        Assert
            .Equal(
                "da39a3ee5e6b4b0d3255bfef95601890afd80709",
                fingerprint);
    }

    [Fact]
    public void Compute_Returns_Forty_Char_Hex_String()
    {
        // SHA1 hex — 40 lowercase hex chars. Locks the format so callers can rely on it
        // being safe to drop into log lines, cache keys, file names, etc.
        var entries
            = new[]
            {
                new WorkspaceFingerprint.FileEntry(
                    Path: "a.cs",
                    Source: "class A {}"),
            };

        var fingerprint
            = WorkspaceFingerprint
                .Compute(
                    entries);

        Assert
            .Equal(
                40,
                fingerprint.Length);

        Assert
            .Matches(
                "^[0-9a-f]{40}$",
                fingerprint);
    }
}
