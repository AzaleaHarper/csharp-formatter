// An attribute whose one argument is an atom stays inline (spec § 3, exception 2); one whose
// argument has parts breaks as a call's would, and two or more arguments always chop.
using System;

namespace Attributes;

[Collection("Printers")]
[InlineData(1)]
[Sample(typeof(Catalogue))]
[Sample(nameof(Catalogue))]
[Sample(Name = "x")]
[Trait(
    "a",
    "b")]
[Sample(
    new[]
    {
        1,
        2,
    })]
[Sample(
    new int[]
    {
        1,
    })]
[Sample(
    Sizes = new[]
    {
        1,
        2,
    })]
[Sample(
    new[]
    {
        1,
        2,
    },
    Name = "x")]
public class Catalogue
{
    [Sample(
        new[]
        {
            "a",
            "b",
        })]
    public int Count { get; set; }
}

[AttributeUsage(AttributeTargets.All)]
public sealed class SampleAttribute
    : Attribute
{
    public SampleAttribute() { }

    public SampleAttribute(
        object value) { }

    public SampleAttribute(
        object value,
        string name) { }

    public string Name { get; set; }

    public int[] Sizes { get; set; }
}
