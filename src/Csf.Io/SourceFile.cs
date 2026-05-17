namespace Csf.Io;

/// <summary>
/// An in-memory representation of a source file: the path it came from, the detected
/// input encoding, and the decoded text.
/// </summary>
public sealed record SourceFile(
    string Path,
    SourceEncoding InputEncoding,
    string Text);
