using System.Text.Json.Serialization;

namespace Csf.Cli;

/// <summary>
/// One mismatch as recorded in the verify-mode JSONL log. Lengths-only by
/// design — the file is still on disk, so the user reproduces the divergent
/// texts via the documented <c>csf --check</c> / <c>csf --daemon --check</c>
/// workflow (see spec §3). No source content lands in the log.
/// </summary>
/// <remarks>
/// <see cref="FirstDiffOffset"/> is <c>-1</c> when either side lacked a
/// <c>FormattedText</c> (e.g. an errored result); otherwise it is the
/// zero-based char offset of the first divergent UTF-16 code unit.
/// </remarks>
public sealed record VerifyMismatchEntry(
    [property: JsonPropertyName("filePath")] string FilePath,
    [property: JsonPropertyName("firstDiffOffset")] int FirstDiffOffset,
    [property: JsonPropertyName("freshStatus")] string FreshStatus,
    [property: JsonPropertyName("freshTextLength")] int FreshTextLength,
    [property: JsonPropertyName("timestampUtc")] string TimestampUtc,
    [property: JsonPropertyName("warmStatus")] string WarmStatus,
    [property: JsonPropertyName("warmTextLength")] int WarmTextLength);

/// <summary>
/// Source-generated JSON context for <see cref="VerifyMismatchEntry"/>.
/// Keeps serialization AOT-safe — no reflection, no IL3050 warnings.
/// </summary>
[JsonSerializable(
    typeof(VerifyMismatchEntry))]
[JsonSourceGenerationOptions(
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    PropertyNameCaseInsensitive = true,
    WriteIndented = false)]
internal sealed partial class VerifyMismatchJsonContext
    : JsonSerializerContext;
