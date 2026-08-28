using System.Text;
using Csf.Daemon;

namespace Csf.Cli;

/// <summary>
/// Mutable TUI state. All access must go through the public methods, which
/// internally hold <see cref="_stateLock"/>.
/// </summary>
internal sealed class TuiState
{
    private readonly StringBuilder _addModalInput
        = new();

    private readonly TuiEventLog _eventLog
        = new();

    private long? _evictions;

    private bool _isAddModalVisible;

    private bool _isDisconnected;

    private bool _isHelpVisible;

    private int? _maxSessions;

    private string? _oldestLoadedAt;

    private int _selectionIndex;

    private WorkspaceSessionInfo[] _sessions
        = Array.Empty<WorkspaceSessionInfo>();

    private readonly object _stateLock
        = new();

    private long? _verifyMismatches;

    private long? _verifySampled;

    public void AddEvent(
        TuiEventEntry entry)
    {
        lock (_stateLock)
        {
            _eventLog
                .Add(
                    entry);
        }
    }

    public void CloseAddModal()
    {
        lock (_stateLock)
        {
            _isAddModalVisible
                = false;
        }
    }

    public string GetAddModalInput()
    {
        lock (_stateLock)
        {
            return _addModalInput
                .ToString();
        }
    }

    public void OpenAddModal()
    {
        lock (_stateLock)
        {
            _addModalInput
                .Clear();

            _isAddModalVisible
                = true;
        }
    }

    public void SelectDown()
    {
        lock (_stateLock)
        {
            if (_sessions.Length == 0)
            {
                _selectionIndex
                    = 0;

                return;
            }

            _selectionIndex
                = Math
                    .Min(
                        _selectionIndex + 1,
                        _sessions.Length - 1);
        }
    }

    public void SelectFirst()
    {
        lock (_stateLock)
        {
            _selectionIndex
                = 0;
        }
    }

    public void SelectLast()
    {
        lock (_stateLock)
        {
            _selectionIndex
                = Math
                    .Max(
                        _sessions.Length - 1,
                        0);
        }
    }

    public void SelectUp()
    {
        lock (_stateLock)
        {
            _selectionIndex
                = Math
                    .Max(
                        _selectionIndex - 1,
                        0);
        }
    }

    public void SetAddModalInput(
        string text)
    {
        lock (_stateLock)
        {
            _addModalInput
                .Clear();

            _addModalInput
                .Append(
                    text);
        }
    }

    public void SetDisconnected(
        bool disconnected)
    {
        lock (_stateLock)
        {
            _isDisconnected
                = disconnected;
        }
    }

    public TuiSnapshot Snapshot()
    {
        lock (_stateLock)
        {
            return new TuiSnapshot(
                AddModalInput: _addModalInput.ToString(),
                AddModalVisible: _isAddModalVisible,
                Disconnected: _isDisconnected,
                EventLog: _eventLog.Snapshot(),
                Evictions: _evictions,
                HelpVisible: _isHelpVisible,
                MaxSessions: _maxSessions,
                OldestLoadedAt: _oldestLoadedAt,
                SelectionIndex: _selectionIndex,
                Sessions: _sessions,
                VerifyMismatches: _verifyMismatches,
                VerifySampled: _verifySampled);
        }
    }

    public void ToggleHelp()
    {
        lock (_stateLock)
        {
            _isHelpVisible
                = !_isHelpVisible;
        }
    }

    public string? TryGetSelectedWorkspaceRoot()
    {
        lock (_stateLock)
        {
            if (_sessions.Length == 0)
            {
                return null;
            }

            return _sessions[_selectionIndex]
                .WorkspaceRoot;
        }
    }

    public void UpdateFromList(
        WorkspaceSessionInfo[]? sessions)
    {
        lock (_stateLock)
        {
            _sessions
                = sessions
                    ?? Array.Empty<WorkspaceSessionInfo>();

            if (_selectionIndex >= _sessions.Length)
            {
                _selectionIndex
                    = Math
                        .Max(
                            _sessions.Length - 1,
                            0);
            }
        }
    }

    public void UpdateFromPing(
        DaemonResponse pingResponse)
    {
        lock (_stateLock)
        {
            _evictions
                = pingResponse
                    .Evictions;

            _maxSessions
                = pingResponse
                    .MaxSessions;

            _oldestLoadedAt
                = pingResponse
                    .LoadedAt;

            _verifyMismatches
                = pingResponse
                    .VerifyMismatches;

            _verifySampled
                = pingResponse
                    .VerifySampled;
        }
    }
}

internal sealed record TuiSnapshot(
    string AddModalInput,
    bool AddModalVisible,
    bool Disconnected,
    long? Evictions,
    IReadOnlyList<TuiEventEntry> EventLog,
    bool HelpVisible,
    int? MaxSessions,
    string? OldestLoadedAt,
    int SelectionIndex,
    IReadOnlyList<WorkspaceSessionInfo> Sessions,
    long? VerifyMismatches,
    long? VerifySampled);
