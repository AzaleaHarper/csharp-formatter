using System.Text;
using Csf.Io;
using Csf.Layout.Rewriters;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Csf.Cli.Tests;

/// <summary>
/// What becomes of a file csf refuses: it stays exactly as it is, byte for byte, unless the
/// cross-file parameter reorder changed it. That reorder rewrote the file's callers in other
/// files as well, so the file gets the reorder's text and nothing more (not the member order,
/// not the layout), and the message says so. The formatter is given the texts the pre-pass
/// would hand it; every kind of refusal goes the same way, each one made through a seam.
/// </summary>
public sealed class RefusedFileTests
    : IDisposable
{
    // The file as it is, its comment on line 3: two parameters csf's order would swap, and a
    // constructor its member order would move above the method.
    private const string AsItIs
        = "class Calc\n{\n    public int Sub(int minuend, int amount) => minuend - amount; // keep\n    public Calc() { }\n}\n";

    // What the pre-pass hands the formatter after both reorders: the comment is on line 4.
    private const string BothReorders
        = "class Calc\n{\n    public Calc() { }\n    public int Sub(int amount, int minuend) => minuend - amount; // keep\n}\n";

    private const string Comment
        = "// keep";

    // The comment above a parameter the reorder moves down a line: on line 4 here, on line 5
    // in the reorder's text.
    private const string CommentAbove
        = "class Calc\n{\n    public int Sub(\n        // keep\n        int minuend,\n        int amount)\n        => minuend - amount;\n}\n";

    private const string CommentAboveSwapped
        = "class Calc\n{\n    public int Sub(\n        int amount,\n        // keep\n        int minuend)\n        => minuend - amount;\n}\n";

    private const string LeftAsItIs
        = "; file left as it is";

    private const string MadeUp
        = "made up";

    // The member reorder's text alone: the comment is on line 4.
    private const string MembersMoved
        = "class Calc\n{\n    public Calc() { }\n    public int Sub(int minuend, int amount) => minuend - amount; // keep\n}\n";

    // The parameter reorder's text alone: the two parameters swapped, the comment on line 3.
    private const string ParametersSwapped
        = "class Calc\n{\n    public int Sub(int amount, int minuend) => minuend - amount; // keep\n    public Calc() { }\n}\n";

    private const string WroteTheReorder
        = "; wrote the parameter reorder only, the file could not be formatted";

    private readonly string _root
        = Directory.CreateTempSubdirectory("csf-refused-file-")
            .FullName;

    /// <summary>Each kind with the line its message names and what it says first.</summary>
    public static TheoryData<RefusalKind, int?, string> Refusals
        => new()
        {
            {
                RefusalKind.RoundTripCheck,
                null,
                "round-trip check failed: made up"
            },
            {
                RefusalKind.LostComment,
                3,
                "csf cannot place the comment \"// keep\""
            },
            {
                RefusalKind.DroppedComment,
                3,
                "csf cannot place the comment \"// keep\" (CommentDropper would drop it)"
            },
            {
                RefusalKind.UnsupportedSyntax,
                null,
                "unsupported syntax: made up"
            },
            {
                RefusalKind.OtherFailure,
                null,
                "made up"
            },
        };

    [Fact]
    public async Task A_Cancelled_Run_Is_No_Refusal_And_Writes_Nothing()
    {
        var path
            = Write(AsItIs);

        FormatRunner.RefusalForTesting
            .Value
            = _ => new OperationCanceledException();

        FormatResult result;

        try
        {
            result
                = await new FormatRunner()
                    .FormatAsync(
                        checkOnly: false,
                        parameterReorderSource: ParametersSwapped,
                        path: path,
                        presuppliedSource: BothReorders,
                        useWorkspace: false);
        }
        finally
        {
            FormatRunner.RefusalForTesting
                .Value
                = null;
        }

        Assert.Equal(
            (FormatStatus.Errored,
             new OperationCanceledException().Message,
             AsItIs),
            (result.Status,
             result.ErrorMessage,
             File.ReadAllText(path)));
    }

    [Fact]
    public async Task A_Formatted_Text_That_Cannot_Be_Written_Is_The_Writes_Error_And_No_Refusal()
    {
        // The folder is not there, so the write fails, as root too; the file is handed over
        // as read.
        var path
            = Path.Combine(
                _root,
                "gone",
                "Calc.cs");

        var result
            = await new FormatRunner()
                .FormatAsync(
                    alreadyRead: new SourceFile(
                        path,
                        SourceEncoding.Utf8NoBom,
                        AsItIs),
                    checkOnly: false,
                    parameterReorderSource: ParametersSwapped,
                    path: path,
                    presuppliedSource: BothReorders,
                    useWorkspace: false);

        Assert.Equal(
            (FormatStatus.Errored,
             (int?)null,
             WriteFailure(path)),
            (result.Status,
             result.ErrorLine,
             result.ErrorMessage));
    }

    [Theory]
    [MemberData(nameof(Refusals))]
    public async Task A_Refused_File_Only_The_Member_Reorder_Would_Change_Stays_As_It_Was(
        RefusalKind kind,
        int? line,
        string sentence)
    {
        var path
            = Write(AsItIs);

        var before
            = File.ReadAllBytes(path);

        var result
            = await RefusedAsync(
                kind,
                parameterReorderSource: null,
                path,
                MembersMoved);

        // The line is the comment's in the file, not in the text the formatter was handed.
        Assert.Equal(
            (FormatStatus.Errored,
             line,
             $"{sentence}{LeftAsItIs}"),
            (result.Status,
             result.ErrorLine,
             result.ErrorMessage));

        Assert.Equal(
            before,
            File.ReadAllBytes(path));
    }

    [Theory]
    [MemberData(nameof(Refusals))]
    public async Task A_Refused_File_The_Parameter_Reorder_Changed_Gets_That_Reorder_And_No_More(
        RefusalKind kind,
        int? line,
        string sentence)
    {
        var path
            = Write(AsItIs);

        var result
            = await RefusedAsync(
                kind,
                ParametersSwapped,
                path,
                BothReorders);

        // Not the member order (the constructor is still below the method), not the layout.
        Assert.Equal(
            (FormatStatus.Errored,
             line,
             $"{sentence}{WroteTheReorder}",
             ParametersSwapped),
            (result.Status,
             result.ErrorLine,
             result.ErrorMessage,
             File.ReadAllText(path)));
    }

    [Fact]
    public async Task A_Reorder_That_Cannot_Be_Written_Is_Said_With_The_Refusal()
    {
        var path
            = Path.Combine(
                _root,
                "gone",
                "Calc.cs");

        var result
            = await RefusedAsync(
                RefusalKind.LostComment,
                CommentAboveSwapped,
                path,
                CommentAboveSwapped,
                alreadyRead: new SourceFile(
                    path,
                    SourceEncoding.Utf8NoBom,
                    CommentAbove));

        // The line is the comment's in the file as it stays, not in the reorder's text.
        Assert.Equal(
            (FormatStatus.Errored,
             (int?)4,
             $"csf cannot place the comment \"{Comment}\"; the parameter reorder could not be written ({WriteFailure(path)}), so calls in other files may no longer match this file"),
            (result.Status,
             result.ErrorLine,
             result.ErrorMessage));
    }

    // The message of the failure a write to `path` ends in.
    private static string WriteFailure(
        string path)
        => Assert.Throws<DirectoryNotFoundException>(
            () => File.WriteAllBytes(
                path,
                []))
            .Message;

    [Fact]
    public async Task A_Reorder_That_Changed_Nothing_Is_Not_Written()
    {
        var path
            = Write(AsItIs);

        var before
            = File.ReadAllBytes(path);

        var result
            = await RefusedAsync(
                RefusalKind.LostComment,
                AsItIs,
                path,
                MembersMoved);

        Assert.Equal(
            (FormatStatus.Errored,
             (int?)3,
             $"csf cannot place the comment \"{Comment}\"{LeftAsItIs}"),
            (result.Status,
             result.ErrorLine,
             result.ErrorMessage));

        // Not even csf's byte order mark.
        Assert.Equal(
            before,
            File.ReadAllBytes(path));
    }

    [Fact]
    public async Task A_Run_Cancelled_Before_The_Reorder_Is_Written_Says_So_And_Throws_Nothing()
    {
        var path
            = Write(AsItIs);

        using CancellationTokenSource cancellation = new();

        // The refusal and the cancellation come together, so the write that follows the
        // refusal is the one the token stops.
        FormatRunner.RefusalForTesting
            .Value
            = _ =>
            {
                cancellation.Cancel();

                return new NotImplementedException(MadeUp);
            };

        FormatResult result;

        try
        {
            result
                = await new FormatRunner()
                    .FormatAsync(
                        cancellationToken: cancellation.Token,
                        checkOnly: false,
                        parameterReorderSource: ParametersSwapped,
                        path: path,
                        presuppliedSource: BothReorders,
                        useWorkspace: false);
        }
        finally
        {
            FormatRunner.RefusalForTesting
                .Value
                = null;
        }

        var stopped
            = await Assert.ThrowsAsync<TaskCanceledException>(
                () => File.WriteAllBytesAsync(
                    path,
                    [],
                    cancellation.Token));

        Assert.Equal(
            (FormatStatus.Errored,
             $"unsupported syntax: {MadeUp}; the parameter reorder could not be written ({stopped.Message}), so calls in other files may no longer match this file",
             AsItIs),
            (result.Status,
             result.ErrorMessage,
             File.ReadAllText(path)));
    }

    [Theory]
    [InlineData(
        false,
        true)]
    [InlineData(
        true,
        false)]
    public async Task A_Run_That_Writes_No_File_Does_Not_Write_The_Reorder_Either(
        bool captureText,
        bool checkOnly)
    {
        var path
            = Write(AsItIs);

        var before
            = File.ReadAllBytes(path);

        var result
            = await RefusedAsync(
                RefusalKind.LostComment,
                ParametersSwapped,
                path,
                BothReorders,
                captureText: captureText,
                checkOnly: checkOnly);

        Assert.Equal(
            (FormatStatus.Errored,
             (int?)3,
             $"csf cannot place the comment \"{Comment}\"{LeftAsItIs}"),
            (result.Status,
             result.ErrorLine,
             result.ErrorMessage));

        Assert.Equal(
            before,
            File.ReadAllBytes(path));
    }

    public void Dispose()
        => Directory.Delete(
            _root,
            recursive: true);

    [Theory]
    [InlineData(
        false,
        5)]
    [InlineData(
        true,
        4)]
    public async Task The_Line_Named_Is_The_Comments_In_The_File_As_The_Run_Leaves_It(
        bool checkOnly,
        int line)
    {
        // Line 4 in the file, line 5 once the reorder is written.
        var path
            = Write(CommentAbove);

        var result
            = await RefusedAsync(
                RefusalKind.LostComment,
                CommentAboveSwapped,
                path,
                CommentAboveSwapped,
                checkOnly: checkOnly);

        Assert.Equal(
            (int?)line,
            result.ErrorLine);
    }

    [Fact]
    public async Task The_Reorder_Is_Written_As_It_Is_Under_Csfs_Byte_Order_Mark()
    {
        // CRLF, and no line break at the end: csf's layout would change both, the reorder
        // changes neither.
        var path
            = Write(
                Crlf(AsItIs));

        await RefusedAsync(
            RefusalKind.RoundTripCheck,
            Crlf(ParametersSwapped),
            path,
            Crlf(BothReorders));

        Assert.Equal(
            Encoding.UTF8
                .GetPreamble()
                .Concat(
                    Encoding.UTF8
                        .GetBytes(
                            Crlf(ParametersSwapped)))
                .ToArray(),
            File.ReadAllBytes(path));
    }

    private string Write(
        string source)
    {
        var path
            = Path.Combine(
                _root,
                "Calc.cs");

        File.WriteAllText(
            path,
            source);

        return path;
    }

    private static string Crlf(
        string text)
        => text
            .Replace(
                "\n",
                "\r\n",
                StringComparison.Ordinal)
            .TrimEnd();

    // Formats `path` with the two texts of the pre-pass, refused in the way of `kind`.
    private static async Task<FormatResult> RefusedAsync(
        RefusalKind kind,
        string? parameterReorderSource,
        string path,
        string presuppliedSource,
        SourceFile? alreadyRead = null,
        bool captureText = false,
        bool checkOnly = false)
    {
        RoundTripCheck.ForcedFailureReasonForTesting
            .Value
            = kind == RefusalKind.RoundTripCheck
            ? MadeUp
            : null;

        RoundTripCheck.LostCommentForTesting
            .Value
            = kind == RefusalKind.LostComment
            ? Comment
            : null;

        FormatRunner.RefusalForTesting
            .Value
            = kind switch
            {
                RefusalKind.DroppedComment => _ => DroppedComment(
                    presuppliedSource),
                RefusalKind.OtherFailure => _ => new InvalidOperationException(
                    MadeUp),
                RefusalKind.UnsupportedSyntax => _ => new NotImplementedException(
                    MadeUp),
                _ => null,
            };

        try
        {
            return await new FormatRunner()
                .FormatAsync(
                    alreadyRead: alreadyRead,
                    captureText: captureText,
                    checkOnly: checkOnly,
                    parameterReorderSource: parameterReorderSource,
                    path: path,
                    presuppliedSource: presuppliedSource,
                    useWorkspace: false);
        }
        finally
        {
            RoundTripCheck.ForcedFailureReasonForTesting
                .Value
                = null;

            RoundTripCheck.LostCommentForTesting
                .Value
                = null;

            FormatRunner.RefusalForTesting
                .Value
                = null;
        }
    }

    // What the rewriters' own check throws for a rewriter that drops the comment of `source`.
    private static CommentCheckException DroppedComment(
        string source)
    {
        var root
            = (CompilationUnitSyntax)CSharpSyntaxTree.ParseText(source)
                .GetRoot();

        return Assert.Throws<CommentCheckException>(
            () => CommentConservation.Verify(
                root,
                [
                    new CommentConservation.RewriteStep(
                        MayDropComments: false,
                        Name: nameof(CommentDropper),
                        Output: new CommentDropper()
                            .Visit(root)),
                ]));
    }

    private sealed class CommentDropper
        : CSharpSyntaxRewriter
    {
        public override SyntaxTrivia VisitTrivia(
            SyntaxTrivia trivia)
            => trivia.IsKind(SyntaxKind.SingleLineCommentTrivia)
            ? default
            : base.VisitTrivia(trivia);
    }

    /// <summary>The ways csf comes to refuse a file.</summary>
    public enum RefusalKind
    {
        RoundTripCheck,
        LostComment,
        DroppedComment,
        UnsupportedSyntax,
        OtherFailure,
    }
}
