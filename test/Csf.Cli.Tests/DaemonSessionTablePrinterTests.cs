using System.Globalization;
using System.Text.RegularExpressions;
using Csf.Daemon;
using Xunit;

namespace Csf.Cli.Tests;

/// <summary>
/// The per-session table <see cref="DaemonSessionTablePrinter"/> writes for the status
/// and admin commands: the header line, the fixed-width row, and the idle column that
/// shows elapsed minutes and seconds, "-" when the daemon sent no usable time, and never
/// a negative span.
/// </summary>
public sealed class DaemonSessionTablePrinterTests
{
    [Fact]
    public void A_Row_Lays_Its_Fields_Out_In_Fixed_Columns()
    {
        var row
            = PrintRow(
                Session(
                    lastAcquiredAt: null,
                    leaseCount: 3,
                    markedForEviction: true,
                    trackedFileCount: 12));

        Assert
            .Equal(
                "/repo                                  2026-01-02T03:04:05Z              12        3   -           marked",
                row);
    }

    [Fact]
    public void A_Row_Without_A_Load_Time_Leaves_The_Column_Blank()
    {
        var row
            = PrintRow(
                Session(
                    lastAcquiredAt: null,
                    loadedAt: null));

        Assert
            .StartsWith(
                "/repo"
                    + new string(
                        ' ',
                        34)
                    + new string(
                        ' ',
                        29),
                row);
    }

    [Fact]
    public void A_Row_Without_A_Mark_Ends_With_The_Idle_Column()
    {
        var row
            = PrintRow(
                Session(
                    lastAcquiredAt: null,
                    markedForEviction: false));

        Assert
            .EndsWith(
                "   -           ",
                row);

        Assert
            .DoesNotContain(
                "marked",
                row);
    }

    [Fact]
    public void A_Table_Is_The_Header_Then_One_Row_Per_Session_In_Order()
    {
        using StringWriter writer
            = new();

        DaemonSessionTablePrinter
            .PrintTable(
                [
                    Session(
                        lastAcquiredAt: null,
                        workspaceRoot: "/first"),
                    Session(
                        lastAcquiredAt: null,
                        workspaceRoot: "/second"),
                ],
                writer);

        var lines
            = writer
                .ToString()
                .Split(
                    Environment.NewLine,
                    StringSplitOptions.RemoveEmptyEntries);

        Assert
            .Equal(
                3,
                lines
                    .Length);

        Assert
            .Equal(
                DaemonSessionTablePrinter.Header,
                lines[0]);

        Assert
            .StartsWith(
                "/first ",
                lines[1]);

        Assert
            .StartsWith(
                "/second ",
                lines[2]);
    }

    [Fact]
    public void An_Empty_Table_Says_So_Instead_Of_Printing_A_Header()
    {
        using StringWriter writer
            = new();

        DaemonSessionTablePrinter
            .PrintTable(
                [],
                writer);

        Assert
            .Equal(
                $"(no warm sessions){Environment.NewLine}",
                writer
                    .ToString());
    }

    [Fact]
    public void Each_Header_Label_Starts_Where_Its_Row_Column_Starts()
    {
        var row
            = PrintRow(
                Session(
                    lastAcquiredAt: null,
                    markedForEviction: true));

        var labelStarts
            = ColumnStarts(
                DaemonSessionTablePrinter.Header);

        var fieldStarts
            = ColumnStarts(
                row);

        // Numeric columns are right-aligned under a left-aligned label; the text columns
        // (WORKSPACE, LOADED, IDLE, MARKED) must start exactly under their label.
        Assert
            .Equal(
                labelStarts[0],
                fieldStarts[0]);

        Assert
            .Equal(
                labelStarts[1],
                fieldStarts[1]);

        Assert
            .Equal(
                labelStarts[4],
                fieldStarts[4]);

        Assert
            .Equal(
                labelStarts[5],
                fieldStarts[5]);
    }

    private static int[] ColumnStarts(
        string line)
        => Regex
            .Matches(
                line,
                "[^ ]+")
            .Select(
                match => match
                    .Index)
            .ToArray();

    [Fact]
    public void Idle_Clamps_A_Future_Acquire_Time_To_Zero()
    {
        Assert
            .Equal(
                "0m 0s",
                IdleColumn(
                    lastAcquiredAt: Wire(
                        DateTimeOffset.UtcNow + TimeSpan.FromHours(1))));
    }

    [Fact]
    public void Idle_Counts_Minutes_And_Seconds_Since_The_Last_Acquire()
    {
        var idle
            = IdleColumn(
                lastAcquiredAt: Wire(
                    DateTimeOffset.UtcNow
                        - TimeSpan
                            .FromMinutes(
                                125)
                        - TimeSpan
                            .FromSeconds(
                                5)));

        Assert
            .Matches(
                "^125m [0-9]+s$",
                idle);
    }

    private static string Wire(
        DateTimeOffset time)
        => time
            .ToString(
                "o",
                CultureInfo.InvariantCulture);

    [Fact]
    public void Idle_Is_A_Dash_When_The_Daemon_Sent_No_Time()
    {
        Assert
            .Equal(
                "-",
                IdleColumn(
                    lastAcquiredAt: null));
    }

    [Fact]
    public void Idle_Is_A_Dash_When_The_Time_Does_Not_Parse()
    {
        Assert
            .Equal(
                "-",
                IdleColumn(
                    lastAcquiredAt: "not-a-time"));
    }

    private static string IdleColumn(
        string? lastAcquiredAt)
    {
        // The idle field is the fourth column of a row; with a mark present it is bounded
        // on both sides, so splitting on runs of spaces isolates it.
        var fields
            = PrintRow(
                Session(
                    lastAcquiredAt,
                    markedForEviction: true))
                .Split(
                    ' ',
                    StringSplitOptions.RemoveEmptyEntries);

        Assert
            .Equal(
                "marked",
                fields[^1]);

        // "-" is one token; "Nm Ns" is two.
        return string
            .Join(
                ' ',
                fields[4..^1]);
    }

    private static string PrintRow(
        WorkspaceSessionInfo session)
    {
        using StringWriter writer
            = new();

        DaemonSessionTablePrinter
            .PrintRow(
                writer,
                session);

        return writer
            .ToString()
            .TrimEnd(
                '\r',
                '\n');
    }

    private static WorkspaceSessionInfo Session(
        string? lastAcquiredAt,
        int leaseCount = 0,
        string? loadedAt = "2026-01-02T03:04:05Z",
        bool markedForEviction = false,
        int trackedFileCount = 0,
        string workspaceRoot = "/repo")
        => new(
            LastAcquiredAt: lastAcquiredAt,
            LeaseCount: leaseCount,
            LoadedAt: loadedAt,
            MarkedForEviction: markedForEviction,
            TrackedFileCount: trackedFileCount,
            WorkspaceRoot: workspaceRoot);

    [Fact]
    public void The_Header_Names_The_Columns_In_Order()
    {
        // The spacing is the row's (see Each_Header_Label_Starts_Where_Its_Row_Column_Starts);
        // this test pins the labels and their order.
        Assert
            .Equal(
                [
                    "WORKSPACE",
                    "LOADED",
                    "FILES",
                    "LEASES",
                    "IDLE",
                    "MARKED"
                ],
                DaemonSessionTablePrinter
                    .Header
                    .Split(
                        ' ',
                        StringSplitOptions.RemoveEmptyEntries));
    }
}
