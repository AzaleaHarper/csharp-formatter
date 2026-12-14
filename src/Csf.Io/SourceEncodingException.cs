namespace Csf.Io;

/// <summary>
/// A file's bytes are not valid in the encoding its byte-order mark names (UTF-8 when it
/// has none). csf leaves such a file as it is.
/// </summary>
public sealed class SourceEncodingException
    : Exception
{
    public SourceEncodingException() { }

    public SourceEncodingException(
        string message)
        : base(
            message) { }

    public SourceEncodingException(
        Exception innerException,
        string message)
        : base(
            message,
            innerException) { }
}
