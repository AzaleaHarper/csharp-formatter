using Xunit;

namespace Csf.Io.Tests;

/// <summary>
/// Tests for <see cref="FormatCache"/> — the on-disk input→output format cache.
/// Design doc <c>docs/plans/</c>.
/// </summary>
public class FormatCacheTests
{
    // Csf.Io does not reference Csf.Domain, so these mechanics tests pass a plain
    // fingerprint string. Its only contract here is to be a stable, hashable input.
    private const string ConfigFingerprint
        = "is=4|st=Space";

    [Fact]
    public void BuildIdentityOf_Is_Order_Independent_And_Set_Sensitive()
    {
        var csfIo
            = typeof(FormatCache)
                .Assembly;

        var coreLib
            = typeof(object)
                .Assembly;

        // Order-independent: the same set of assemblies yields the same identity
        // regardless of argument order.
        Assert
            .Equal(
                FormatCache
                    .BuildIdentityOf(
                        csfIo,
                        coreLib),
                FormatCache
                    .BuildIdentityOf(
                        coreLib,
                        csfIo));

        // Set-sensitive: adding an assembly changes the identity, so a change to
        // ANY formatting assembly invalidates the cache (the bug this guards
        // against: keying on one assembly missed changes in the others).
        Assert
            .NotEqual(
                FormatCache
                    .BuildIdentityOf(
                        csfIo),
                FormatCache
                    .BuildIdentityOf(
                        csfIo,
                        coreLib));
    }

    [Fact]
    public void Clear_Deletes_The_Cache_Directory()
    {
        var repo
            = NewRepoDir();

        try
        {
            var file
                = Path
                    .Combine(
                        repo,
                        "a.cs");

            File
                .WriteAllText(
                    file,
                    "class C { }");

            new FormatCache()
                .Store(
                    file,
                    "X",
                    FormatCache
                        .ComputeKey(
                            configFingerprint: ConfigFingerprint,
                            inputText: "class C { }",
                            useWorkspace: true));

            Assert
                .True(
                    Directory
                        .Exists(
                            Path
                                .Combine(
                                    repo,
                                    ".csf-cache")));

            FormatCache
                .Clear(
                    file);

            Assert
                .False(
                    Directory
                        .Exists(
                            Path
                                .Combine(
                                    repo,
                                    ".csf-cache")));
        }
        finally
        {
            Directory
                .Delete(
                    repo,
                    recursive: true);
        }
    }

    // A repo is just a directory with a `.git` entry — discovery only looks for
    // that, it never invokes git.
    private static string NewRepoDir()
    {
        var dir
            = Path
                .Combine(
                    Path.GetTempPath(),
                    "csf-cache-repo-" + Guid.NewGuid().ToString("N"));

        Directory
            .CreateDirectory(
                Path
                    .Combine(
                        dir,
                        ".git"));

        return dir;
    }

    [Fact]
    public void Clear_Deletes_The_Cache_Directory_Given_The_Repo_Root_Directory()
    {
        var repo
            = NewRepoDir();

        try
        {
            var file
                = Path
                    .Combine(
                        repo,
                        "a.cs");

            File
                .WriteAllText(
                    file,
                    "class C { }");

            new FormatCache()
                .Store(
                    file,
                    "X",
                    FormatCache
                        .ComputeKey(
                            configFingerprint: ConfigFingerprint,
                            inputText: "class C { }",
                            useWorkspace: true));

            Assert
                .True(
                    Directory
                        .Exists(
                            Path
                                .Combine(
                                    repo,
                                    ".csf-cache")));

            // Clear given the repo root *directory* (as `csf --clear-cache .`
            // passes), not a file path.
            FormatCache
                .Clear(
                    repo);

            Assert
                .False(
                    Directory
                        .Exists(
                            Path
                                .Combine(
                                    repo,
                                    ".csf-cache")));
        }
        finally
        {
            Directory
                .Delete(
                    repo,
                    recursive: true);
        }
    }

    [Fact]
    public void ComputeKey_Differs_On_Config_Fingerprint()
    {
        // Same input and workspace mode, different config fingerprint: the key must
        // differ, so a .editorconfig edit that changes formatted output invalidates
        // the previously-cached entry instead of serving stale output.
        Assert
            .NotEqual(
                FormatCache
                    .ComputeKey(
                        configFingerprint: "is=4|st=Space",
                        inputText: "class C { }",
                        useWorkspace: true),
                FormatCache
                    .ComputeKey(
                        configFingerprint: "is=2|st=Space",
                        inputText: "class C { }",
                        useWorkspace: true));
    }

    [Fact]
    public void ComputeKey_Differs_On_Input_Text()
    {
        Assert
            .NotEqual(
                FormatCache
                    .ComputeKey(
                        configFingerprint: ConfigFingerprint,
                        inputText: "class C { }",
                        useWorkspace: true),
                FormatCache
                    .ComputeKey(
                        configFingerprint: ConfigFingerprint,
                        inputText: "class D { }",
                        useWorkspace: true));
    }

    [Fact]
    public void ComputeKey_Differs_On_Workspace_Mode()
    {
        Assert
            .NotEqual(
                FormatCache
                    .ComputeKey(
                        configFingerprint: ConfigFingerprint,
                        inputText: "class C { }",
                        useWorkspace: true),
                FormatCache
                    .ComputeKey(
                        configFingerprint: ConfigFingerprint,
                        inputText: "class C { }",
                        useWorkspace: false));
    }

    [Fact]
    public void ComputeKey_Is_A_40_Char_Hex_String()
    {
        var key
            = FormatCache
                .ComputeKey(
                    configFingerprint: ConfigFingerprint,
                    inputText: "class C { }",
                    useWorkspace: true);

        Assert
            .Equal(
                40,
                key.Length);

        Assert
            .All(
                key,
                character => Assert.Contains(character, "0123456789abcdef"));
    }

    [Fact]
    public void ComputeKey_Is_Stable_For_The_Same_Input()
    {
        Assert
            .Equal(
                FormatCache
                    .ComputeKey(
                        configFingerprint: ConfigFingerprint,
                        inputText: "class C { }",
                        useWorkspace: true),
                FormatCache
                    .ComputeKey(
                        configFingerprint: ConfigFingerprint,
                        inputText: "class C { }",
                        useWorkspace: true));
    }

    [Fact]
    public void Store_Creates_A_Self_Ignoring_Cache_Directory()
    {
        var repo
            = NewRepoDir();

        try
        {
            var file
                = Path
                    .Combine(
                        repo,
                        "a.cs");

            File
                .WriteAllText(
                    file,
                    "class C { }");

            new FormatCache()
                .Store(
                    file,
                    "X",
                    FormatCache
                        .ComputeKey(
                            configFingerprint: ConfigFingerprint,
                            inputText: "class C { }",
                            useWorkspace: true));

            Assert
                .Equal(
                    "*\n",
                    File
                        .ReadAllText(
                            Path
                                .Combine(
                                    repo,
                                    ".csf-cache",
                                    ".gitignore")));
        }
        finally
        {
            Directory
                .Delete(
                    repo,
                    recursive: true);
        }
    }

    [Fact]
    public void Store_Deletes_Stale_Version_Directories()
    {
        var repo
            = NewRepoDir();

        try
        {
            var staleVersionDirectory
                = Path
                    .Combine(
                        repo,
                        ".csf-cache",
                        "staleversiondirectory0000000000");

            Directory
                .CreateDirectory(
                    staleVersionDirectory);

            File
                .WriteAllText(
                    Path
                        .Combine(
                            staleVersionDirectory,
                            "old"),
                    "old");

            var file
                = Path
                    .Combine(
                        repo,
                        "a.cs");

            File
                .WriteAllText(
                    file,
                    "class C { }");

            new FormatCache()
                .Store(
                    file,
                    "X",
                    FormatCache
                        .ComputeKey(
                            configFingerprint: ConfigFingerprint,
                            inputText: "class C { }",
                            useWorkspace: true));

            Assert
                .False(
                    Directory
                        .Exists(
                            staleVersionDirectory));
        }
        finally
        {
            Directory
                .Delete(
                    repo,
                    recursive: true);
        }
    }

    [Fact]
    public void Store_Supersedes_The_Previous_Entry_For_A_File()
    {
        var repo
            = NewRepoDir();

        try
        {
            var file
                = Path
                    .Combine(
                        repo,
                        "a.cs");

            File
                .WriteAllText(
                    file,
                    "class C { }");

            FormatCache formatCache
                = new();

            var keyOne
                = FormatCache
                    .ComputeKey(
                        configFingerprint: ConfigFingerprint,
                        inputText: "version one",
                        useWorkspace: true);

            var keyTwo
                = FormatCache
                    .ComputeKey(
                        configFingerprint: ConfigFingerprint,
                        inputText: "version two",
                        useWorkspace: true);

            formatCache
                .Store(
                    file,
                    "OUTPUT ONE",
                    keyOne);

            formatCache
                .Store(
                    file,
                    "OUTPUT TWO",
                    keyTwo);

            // The second Store superseded the first — the old key is a miss,
            // and the file has exactly one cache entry, not two.
            Assert
                .Null(
                    formatCache
                        .TryGet(
                            file,
                            keyOne));

            Assert
                .Equal(
                    "OUTPUT TWO",
                    formatCache
                        .TryGet(
                            file,
                            keyTwo));
        }
        finally
        {
            Directory
                .Delete(
                    repo,
                    recursive: true);
        }
    }

    [Fact]
    public void Store_Then_TryGet_Round_Trips_The_Output()
    {
        var repo
            = NewRepoDir();

        try
        {
            var file
                = Path
                    .Combine(
                        repo,
                        "a.cs");

            File
                .WriteAllText(
                    file,
                    "class C { }");

            FormatCache formatCache
                = new();

            var key
                = FormatCache
                    .ComputeKey(
                        configFingerprint: ConfigFingerprint,
                        inputText: "class C { }",
                        useWorkspace: true);

            formatCache
                .Store(
                    file,
                    "FORMATTED OUTPUT",
                    key);

            Assert
                .Equal(
                    "FORMATTED OUTPUT",
                    formatCache
                        .TryGet(
                            file,
                            key));
        }
        finally
        {
            Directory
                .Delete(
                    repo,
                    recursive: true);
        }
    }

    [Fact]
    public void TryGet_Is_A_Miss_For_An_Unknown_Key()
    {
        var repo
            = NewRepoDir();

        try
        {
            var file
                = Path
                    .Combine(
                        repo,
                        "a.cs");

            File
                .WriteAllText(
                    file,
                    "class C { }");

            Assert
                .Null(
                    new FormatCache()
                        .TryGet(
                            file,
                            "0000000000000000000000000000000000000000"));
        }
        finally
        {
            Directory
                .Delete(
                    repo,
                    recursive: true);
        }
    }

    [Fact]
    public void TryGet_Returns_Null_Outside_A_Git_Repo()
    {
        var dir
            = Path
                .Combine(
                    Path.GetTempPath(),
                    "csf-cache-nogit-" + Guid.NewGuid().ToString("N"));

        Directory
            .CreateDirectory(
                dir);

        try
        {
            var file
                = Path
                    .Combine(
                        dir,
                        "a.cs");

            File
                .WriteAllText(
                    file,
                    "class C { }");

            // No .git anywhere up the tree → no repo root → cache unavailable.
            Assert
                .Null(
                    new FormatCache()
                        .TryGet(
                            file,
                            "anykey"));
        }
        finally
        {
            Directory
                .Delete(
                    dir,
                    recursive: true);
        }
    }
}

public class FormatCacheComputeKeyTests
{
    [Fact]
    public void ComputeKey_Differs_Between_Two_Distinct_Fingerprints()
    {
        // Sibling-file edit case: fingerprint X → Y must yield a fresh key, miss, refresh.
        var keyAtX
            = FormatCache
                .ComputeKey(
                    configFingerprint: "cf",
                    inputText: "class A {}",
                    useWorkspace: true,
                    workspaceFingerprint: new string(
                        'a',
                        40));

        var keyAtY
            = FormatCache
                .ComputeKey(
                    configFingerprint: "cf",
                    inputText: "class A {}",
                    useWorkspace: true,
                    workspaceFingerprint: new string(
                        'b',
                        40));

        Assert
            .NotEqual(
                keyAtX,
                keyAtY);
    }

    [Fact]
    public void ComputeKey_With_Non_Null_Fingerprint_Differs_From_The_Null_Path()
    {
        // The whole point: when a CrossFile rule is enabled and the workspace publishes
        // a fingerprint, the key must change so cross-file effects don't serve stale.
        var nullKey
            = FormatCache
                .ComputeKey(
                    configFingerprint: "cf",
                    inputText: "class A {}",
                    useWorkspace: true,
                    workspaceFingerprint: null);

        var fingerprintedKey
            = FormatCache
                .ComputeKey(
                    configFingerprint: "cf",
                    inputText: "class A {}",
                    useWorkspace: true,
                    workspaceFingerprint: "0123456789abcdef0123456789abcdef01234567");

        Assert
            .NotEqual(
                nullKey,
                fingerprintedKey);
    }

    [Fact]
    public void ComputeKey_With_Null_Fingerprint_Matches_The_Three_Arg_Form_Byte_For_Byte()
    {
        // Backwards compat: a caller that doesn't supply a workspace fingerprint must
        // produce the SAME hash as today's three-arg call site, so existing `.csf-cache`
        // entries computed under the old key shape still hit after this change ships.
        var threeArgKey
            = FormatCache
                .ComputeKey(
                    configFingerprint: "cf",
                    inputText: "class A {}",
                    useWorkspace: true);

        var fourArgKey
            = FormatCache
                .ComputeKey(
                    configFingerprint: "cf",
                    inputText: "class A {}",
                    useWorkspace: true,
                    workspaceFingerprint: null);

        Assert
            .Equal(
                threeArgKey,
                fourArgKey);
    }
}
