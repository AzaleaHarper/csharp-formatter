namespace Csf.Razor;

/// <summary>
/// A construct csf has no rule for, or cannot lay out. The construct it was thrown in, or the
/// one around it, is then kept as it is written.
/// </summary>
public sealed class UnreadableViewException
    : Exception
{
    public UnreadableViewException() { }

    public UnreadableViewException(
        string message)
        : base(message) { }

    public UnreadableViewException(
        string message,
        Exception innerException)
        : base(
            message,
            innerException) { }
}
