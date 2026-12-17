using Csf.Domain;
using Csf.Workspace.Loading;
using Csf.Workspace.Tests.Loading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace Csf.Workspace.Tests;

/// <summary>
/// A file is known clean under exactly the key it was recorded with: another content, another
/// resolved setting, another build, or a rebuilt compilation misses, and a refresh that
/// rebuilds one project's reverse cone changes the identity of that cone's files alone.
/// </summary>
public sealed class CleanFileMemoTests
{
    private const string CallerPath
        = "/repo/App/Caller.cs";

    private const string UtilPath
        = "/repo/Lib/Util.cs";

    private static readonly Guid Build
        = Guid.NewGuid();

    [Fact]
    public void A_File_Is_Known_Clean_Under_The_Key_It_Was_Recorded_With_And_Its_Warnings_Are_Kept()
    {
        CleanFileMemo memo
            = new();

        var key
            = Key(
                "class A { }");

        Assert
            .False(
                memo
                    .IsKnownClean(
                        UtilPath,
                        key,
                        out _));

        memo
            .Record(
                UtilPath,
                key,
                [
                    "left unchanged: a warning"
                ]);

        Assert
            .True(
                memo
                    .IsKnownClean(
                        UtilPath,
                        Key(
                            "class A { }"),
                        out var warnings));

        Assert
            .Equal(
                [
                    "left unchanged: a warning"
                ],
                warnings);

        Assert
            .Equal(
                1,
                memo.Count);

        // Another path under the same key is another file.
        Assert
            .False(
                memo
                    .IsKnownClean(
                        CallerPath,
                        key,
                        out _));
    }

    [Fact]
    public void A_File_With_A_Dead_Member_Candidate_Or_A_Todo_Marker_Is_Not_Covered()
    {
        Assert
            .True(
                CleanFileMemo
                    .Covers(
                        hasDeadMemberCandidates: false,
                        "class A { }"));

        Assert
            .False(
                CleanFileMemo
                    .Covers(
                        hasDeadMemberCandidates: true,
                        "class A { }"));

        Assert
            .False(
                CleanFileMemo
                    .Covers(
                        hasDeadMemberCandidates: false,
                        "class A { } // TODO: later"));
    }

    [Fact]
    public void A_Rebuilt_Compilation_Misses_And_One_Outside_The_Cone_Still_Hits()
    {
        var workspaceModel
            = CrossProjectWorkspace();

        CleanFileMemo memo
            = new();

        Assert
            .Equal(
                IdentityOf(
                    memo,
                    UtilPath,
                    workspaceModel),
                IdentityOf(
                    memo,
                    UtilPath,
                    workspaceModel));

        Assert
            .NotEqual(
                IdentityOf(
                    memo,
                    UtilPath,
                    workspaceModel),
                IdentityOf(
                    memo,
                    CallerPath,
                    workspaceModel));

        // A file no compilation parses binds against the fallback alone.
        Assert
            .Equal(
                string.Empty,
                IdentityOf(
                    memo,
                    "/repo/Elsewhere.cs",
                    workspaceModel));

        memo
            .Record(
                UtilPath,
                Key(
                    "class A { }",
                    compilationIdentity: IdentityOf(
                        memo,
                        UtilPath,
                        workspaceModel)),
                []);

        memo
            .Record(
                CallerPath,
                Key(
                    "class A { }",
                    compilationIdentity: IdentityOf(
                        memo,
                        CallerPath,
                        workspaceModel)),
                []);

        // An edit to the caller rebuilds App alone: Util's file still hits, the caller misses.
        var callerRefreshed
            = workspaceModel
                .WithRewrittenFiles(
                    new Dictionary<string, string>
                    {
                        [CallerPath]
                            = "public class Caller { void Use() { Util.M(1, 2); Util.M(3, 4); } }",
                    });

        Assert
            .True(
                memo
                    .IsKnownClean(
                        UtilPath,
                        Key(
                            "class A { }",
                            compilationIdentity: IdentityOf(
                                memo,
                                UtilPath,
                                callerRefreshed)),
                        out _));

        Assert
            .False(
                memo
                    .IsKnownClean(
                        CallerPath,
                        Key(
                            "class A { }",
                            compilationIdentity: IdentityOf(
                                memo,
                                CallerPath,
                                callerRefreshed)),
                        out _));

        // An edit to Util rebuilds its reverse cone, App included: both miss.
        var utilRefreshed
            = workspaceModel
                .WithRewrittenFiles(
                    new Dictionary<string, string>
                    {
                        [UtilPath]
                            = "public static class Util { public static void M(int zed, int alpha) { } public static void N() { } }",
                    });

        Assert
            .False(
                memo
                    .IsKnownClean(
                        UtilPath,
                        Key(
                            "class A { }",
                            compilationIdentity: IdentityOf(
                                memo,
                                UtilPath,
                                utilRefreshed)),
                        out _));

        Assert
            .False(
                memo
                    .IsKnownClean(
                        CallerPath,
                        Key(
                            "class A { }",
                            compilationIdentity: IdentityOf(
                                memo,
                                CallerPath,
                                utilRefreshed)),
                        out _));
    }

    private static WorkspaceModel CrossProjectWorkspace()
    {
        var utilCompilation
            = CompilationOf(
                "Lib",
                UtilPath,
                "public static class Util { public static void M(int zed, int alpha) { } }");

        var callerCompilation
            = CompilationOf(
                "App",
                CallerPath,
                "public class Caller { void Use() { Util.M(1, 2); } }",
                utilCompilation);

        return new WorkspaceModel(
            Compilations: [
                ProjectCompilationFactory
                    .Of(
                        callerCompilation,
                        "/repo/App/App.csproj",
                        new TargetFramework(
                            "net9.0")),
                ProjectCompilationFactory
                    .Of(
                        utilCompilation,
                        "/repo/Lib/Lib.csproj",
                        new TargetFramework(
                            "net9.0")),
            ],
            FormattingScope: [],
            Universe: [
                CallerPath,
                UtilPath
            ]);
    }

    private static CSharpCompilation CompilationOf(
        string assemblyName,
        string path,
        string source,
        CSharpCompilation? reference = null)
    {
        var compilation
            = CSharpCompilation
                .Create(
                    assemblyName,
                    [
                        CSharpSyntaxTree
                            .ParseText(
                                source,
                                path: path)
                    ],
                    [
                        MetadataReference
                            .CreateFromFile(
                                typeof(object)
                                    .Assembly
                                    .Location)
                    ],
                    new CSharpCompilationOptions(
                        OutputKind.DynamicallyLinkedLibrary));

        return reference is null
            ? compilation
            : compilation
                .AddReferences(
                    reference.ToMetadataReference());
    }

    private static string IdentityOf(
        CleanFileMemo memo,
        string path,
        WorkspaceModel workspaceModel)
        => memo
            .CompilationIdentityOf(
                workspaceModel
                    .ProjectCompilationsContaining(
                        path));

    [Fact]
    public void Another_Build_Misses()
    {
        CleanFileMemo memo
            = new();

        memo
            .Record(
                UtilPath,
                Key(
                    "class A { }"),
                []);

        Assert
            .False(
                memo
                    .IsKnownClean(
                        UtilPath,
                        Key(
                            "class A { }") with
                        {
                            BuildIdentity = Guid.NewGuid(),
                        },
                        out _));
    }

    [Fact]
    public void Another_Content_Or_Encoding_Misses()
    {
        CleanFileMemo memo
            = new();

        memo
            .Record(
                UtilPath,
                Key(
                    "class A { }"),
                []);

        Assert
            .False(
                memo
                    .IsKnownClean(
                        UtilPath,
                        Key(
                            "class A { int x; }"),
                        out _));

        Assert
            .False(
                memo
                    .IsKnownClean(
                        UtilPath,
                        Key(
                            "class A { }",
                            encoding: "Utf8Bom"),
                        out _));

        Assert
            .Equal(
                CleanFileMemo
                    .ContentHashOf(
                        "Utf8NoBom",
                        "class A { }"),
                CleanFileMemo
                    .ContentHashOf(
                        "Utf8NoBom",
                        "class A { }"));
    }

    [Fact]
    public void Another_Setting_Misses_And_Equal_Settings_Built_Apart_Match()
    {
        var fingerprint
            = CleanFileMemo
                .SettingsFingerprintOf(
                    Options(),
                    memberReorderEnabled: true);

        Assert
            .Equal(
                fingerprint,
                CleanFileMemo
                    .SettingsFingerprintOf(
                        Options(),
                        memberReorderEnabled: true));

        Assert
            .NotEqual(
                fingerprint,
                CleanFileMemo
                    .SettingsFingerprintOf(
                        Options(),
                        memberReorderEnabled: false));

        Assert
            .NotEqual(
                fingerprint,
                CleanFileMemo
                    .SettingsFingerprintOf(
                        Options(
                            disabledRule: "redundant_cast"),
                        memberReorderEnabled: true));

        Assert
            .NotEqual(
                fingerprint,
                CleanFileMemo
                    .SettingsFingerprintOf(
                        Options(
                            indentSize: 2),
                        memberReorderEnabled: true));

        Assert
            .NotEqual(
                fingerprint,
                CleanFileMemo
                    .SettingsFingerprintOf(
                        Options(
                            rawKey: (
                                "generated_code",
                                "true")),
                        memberReorderEnabled: true));

        CleanFileMemo memo
            = new();

        memo
            .Record(
                UtilPath,
                Key(
                    "class A { }"),
                []);

        Assert
            .False(
                memo
                    .IsKnownClean(
                        UtilPath,
                        Key(
                            "class A { }") with
                        {
                            SettingsFingerprint
                                = CleanFileMemo
                                    .SettingsFingerprintOf(
                                        Options(
                                            indentSize: 2),
                                        memberReorderEnabled: true),
                        },
                        out _));
    }

    [Fact]
    public void Clear_Forgets_Every_File_And_RecordRun_Is_Read_Back()
    {
        CleanFileMemo memo
            = new();

        memo
            .Record(
                UtilPath,
                Key(
                    "class A { }"),
                []);

        memo
            .RecordRun(
                recordedCount: 1,
                skippedCount: 2);

        Assert
            .Equal(
                1,
                memo.LastRecordedCount);

        Assert
            .Equal(
                2,
                memo.LastSkippedCount);

        memo
            .Clear();

        Assert
            .Equal(
                0,
                memo.Count);

        Assert
            .False(
                memo
                    .IsKnownClean(
                        UtilPath,
                        Key(
                            "class A { }"),
                        out _));
    }

    private static CleanFileKey Key(
        string text,
        string compilationIdentity = "",
        string encoding = "Utf8NoBom")
        => new(
            BuildIdentity: Build,
            CompilationIdentity: compilationIdentity,
            ContentHash: CleanFileMemo
                .ContentHashOf(
                    encoding,
                    text),
            SettingsFingerprint: CleanFileMemo
                .SettingsFingerprintOf(
                    Options(),
                    memberReorderEnabled: true));

    private static CsfOptions Options(
        string? disabledRule = null,
        int indentSize = 4,
        (string Key, string Value)? rawKey = null)
    {
        HashSet<string> disabledRuleIds
            = new(
                StringComparer.Ordinal);

        if (disabledRule is not null)
        {
            disabledRuleIds
                .Add(
                    disabledRule);
        }

        Dictionary<string, string> rawKeys
            = new(
                StringComparer.Ordinal);

        if (rawKey is { } pair)
        {
            rawKeys[pair.Key]
                = pair
                    .Value;
        }

        return CsfOptions.Default with
        {
            DisabledRuleIds = disabledRuleIds,
            RawKeys = rawKeys,
            Whitespace
                = WhitespaceOptions.Default with
                {
                    IndentSize = indentSize,
                },
        };
    }
}
