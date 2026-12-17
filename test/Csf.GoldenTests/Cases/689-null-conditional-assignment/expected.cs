// A null-conditional assignment `a?.b = c` writes through a chain only when every
// receiver is non-null; compound forms and element targets are the same shape.
using System.Collections.Generic;

namespace Dispatch;

public class Parcel
{
    public string? Label { get; set; }

    public Parcel? Next { get; set; }

    public Dictionary<string, string>? Tags { get; set; }

    public int[]? Weights { get; set; }
}

public static class Labeller
{
    public static void Apply(
        Dictionary<string, string>? defaults,
        int index,
        string label,
        Parcel? parcel)
    {
        parcel
            ?.Label
            = label;

        parcel
            ?.Next
            ?.Label
            = label
                .ToUpperInvariant();

        parcel
            ?.Weights
            ?[index]
            = 5;

        parcel
            ?.Weights
            ?[0]
            += index;

        parcel
            ?.Tags
            ?["carrier"]
            = defaults
                ?["carrier"]
                ?? "unknown";

        parcel
            ?.Next
            ?.Next
            ?.Label
            = string
                .Concat(
                    label,
                    " (forwarded twice through the depot network before delivery)",
                    index
                        .ToString());
    }
}
