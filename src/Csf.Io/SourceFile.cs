namespace Csf.Io;

/// <summary>A source file as read: its path, the encoding its bytes were in, and its text.</summary>
public sealed record SourceFile(
    string Path,
    SourceEncoding InputEncoding,
    string Text);
