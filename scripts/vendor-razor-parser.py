#!/usr/bin/env python3
"""Copies the Razor parser out of a dotnet/roslyn checkout into src/Csf.RazorParser/Vendor.

Microsoft publishes no Razor parser that a program may call: every syntax type is internal.
csf therefore carries the parser's source, MIT-licensed, at the commit named in
src/Csf.RazorParser/README.md. This script is how that copy was made and how it is renewed:

    git clone --filter=blob:none https://github.com/dotnet/roslyn && git -C roslyn checkout <commit>
    scripts/vendor-razor-parser.py roslyn

It copies the files listed in src/Csf.RazorParser/vendored-files.txt, writes the English
resource strings they use as C#, and makes the few cuts in PATCHES, each of which removes a
reach into the parts that are not copied (tag helper binding, code generation), and the one in
`in_place`, which makes the parser's time grow with a page's length. A cut whose text is not
found stops the script. A file the new version needs shows as a compile error: add it to
the list and run the script again.
"""

import pathlib
import re
import shutil
import sys
import xml.etree.ElementTree as ElementTree

ROOT = pathlib.Path(__file__).resolve().parent.parent / "src" / "Csf.RazorParser"
VENDOR = ROOT / "Vendor"
COMPILER = "Compiler/Microsoft.CodeAnalysis.Razor.Compiler/src/"
SHARED = "Shared/Microsoft.AspNetCore.Razor."

# csf formats csf's own source, and this is not. The key `generated_code` in .editorconfig would do
# it too, but the C# compiler reads that key as well and then ignores the nullable annotations.
SKIP = "// @csformat-skip: copied, see README.md in src/Csf.RazorParser\n"

RESOURCES = [
    (COMPILER + "Language/Resources.resx", "Microsoft.AspNetCore.Razor.Language", "Resources"),
    (
        SHARED + "SharedUtilities/Resources/CollectionUtilitiesSR.resx",
        "Microsoft.AspNetCore.Razor.SharedUtilities.Resources",
        "CollectionUtilitiesSR",
    ),
]


def cut(text, start, end, name):
    """Removes the text from `start` up to `end`, which stays."""
    first = text.find(start)
    last = text.find(end, first + len(start)) if first >= 0 else -1
    if last < 0:
        raise SystemExit(f"{name}: the text to cut is not there any more: {start!r}")
    return text[:first] + text[last:]


def swap(text, old, new, name):
    if old not in text:
        raise SystemExit(f"{name}: the text to replace is not there any more: {old!r}")
    return text.replace(old, new)


def in_place(name, text):
    """What an open element follows is put aside as it is and put back, not copied twice.

    Roslyn's parser copies everything in front of a start tag into a list, and back at the end
    tag: a paragraph of 20,000 elements took it minutes. The tree is the same.
    """
    if name == "SyntaxListBuilder.cs":
        return swap(
            text,
            "    public void Clear()\n",
            "    // csf: hands out what it holds without copying it, and starts anew.\n"
            "    internal (ArrayElement<GreenNode>[] Nodes, int Count) Detach()\n"
            "    {\n"
            "        var held = (_nodes, Count);\n"
            "        _nodes = [];\n"
            "        Count = 0;\n"
            "        return held;\n"
            "    }\n\n"
            "    // csf: takes it back; nothing may have been added since `Consume`.\n"
            "    internal void Attach((ArrayElement<GreenNode>[] Nodes, int Count) held)\n"
            "    {\n"
            "        if (Count != 0)\n"
            "        {\n"
            "            throw new InvalidOperationException();\n"
            "        }\n\n"
            "        (_nodes, Count) = held;\n"
            "    }\n\n"
            "    public void Clear()\n",
            name,
        )
    if name == "SyntaxListBuilderOfT.cs":
        return swap(
            text,
            "    public SyntaxList<TNode> Consume()\n",
            "    // csf: see SyntaxListBuilder.\n"
            "    internal (ArrayElement<GreenNode>[] Nodes, int Count) Detach() => _builder.Detach();\n\n"
            "    internal void Attach((ArrayElement<GreenNode>[] Nodes, int Count) held) => _builder.Attach(held);\n\n"
            "    public SyntaxList<TNode> Consume()\n",
            name,
        )
    if name == "HtmlMarkupParser.cs":
        for old, new in [
            ("tagStart, builder.Consume(), isWellFormed", "tagStart, builder.Detach(), isWellFormed"),
            ("builder.AddRange(tracker.PreviousNodes)", "builder.Attach(tracker.PreviousNodes)"),
            ("builder.AddRange(tagTracker.PreviousNodes)", "builder.Attach(tagTracker.PreviousNodes)"),
            ("var previousNodes = builder.Consume()", "var previousNodes = builder.Detach()"),
            ("builder.AddRange(previousNodes)", "builder.Attach(previousNodes)"),
            ("SyntaxList<RazorSyntaxNode> previousNodes", "(Syntax.ArrayElement<Syntax.GreenNode>[] Nodes, int Count) previousNodes"),
            ("SyntaxList<RazorSyntaxNode> PreviousNodes", "(Syntax.ArrayElement<Syntax.GreenNode>[] Nodes, int Count) PreviousNodes"),
        ]:
            text = swap(text, old, new, name)
    return text


def patch(name, text):
    text = in_place(name, text)
    # The debugger's view of a node: it reads tag helper bindings.
    if name == "RazorSyntaxNode.cs" and "SerializedValue" in text:
        return cut(text, "    // For debugging\n", "    public abstract", name)
    if name == "SyntaxToken.cs" and "SerializedValue" in text:
        return cut(text, "    // For debugging\n", "    public SyntaxKind Kind", name)
    if name == "RazorDiagnosticFactory.cs":
        return swap(text, "nameof(TagMatchingRuleDescriptor.TagStructure)", '"TagStructure"', name)
    # Equality by checksum, which brings a hash library along.
    if name == "RazorDiagnostic.cs":
        text = swap(text, "using Microsoft.AspNetCore.Razor.Utilities;\n", "using System.Linq;\n", name)
        text = swap(text, "using Microsoft.AspNetCore.Razor.Utilities.Shared.Resources;\n", "", name)
        text = swap(text, "    private Checksum? _checksum;\n\n", "", name)
        text = cut(text, "    internal Checksum Checksum\n", "    public string GetMessage()", name)
        text = swap(
            text,
            "           Checksum.Equals(other.Checksum);",
            "           Id == other.Id && Span.Equals(other.Span) && _args.SequenceEqual(other._args);",
            name,
        )
        return swap(text, "=> Checksum.GetHashCode();", "=> HashCode.Combine(Id, Span);", name)
    # Reading a document from a Razor project.
    if name == "RazorSourceDocument.cs":
        marker = text.find('<paramref name="projectItem"/>')
        if marker < 0:
            raise SystemExit(f"{name}: no overload for a project item any more")
        first = text.rfind("    /// <summary>", 0, marker)
        last = text.find("    /// <summary>\n    /// Creates a", marker)
        return text[:first] + text[last:]
    return text


def resource_class(resx, namespace, name, used):
    lines = [
        "// <auto-generated/>",
        f"// The English strings of {resx.split('/')[-1]}, written by scripts/vendor-razor-parser.py.",
        "#nullable enable",
        "",
        f"namespace {namespace};",
        "",
        f"internal static class {name}",
        "{",
    ]
    for data in ElementTree.parse(SOURCE / resx).getroot().findall("data"):
        raw = data.get("name")
        key = f"_{raw}" if raw[0].isdigit() else raw
        if key not in used and f"Format{raw}" not in used:
            continue
        value = (data.find("value").text or "").replace('"', '""')
        lines.append(f'    internal static string {key} => @"{value}";')
        holes = [int(number) for number in re.findall(r"\{(\d+)", value)]
        if holes:
            names = [f"p{index}" for index in range(max(holes) + 1)]
            parameters = ", ".join(f"object? {parameter}" for parameter in names)
            lines.append(
                f"    internal static string Format{raw}({parameters})"
                f" => string.Format(System.Globalization.CultureInfo.CurrentCulture, {key}, {', '.join(names)});"
            )
    return "\n".join(lines + ["}", ""])


def main():
    names = (ROOT / "vendored-files.txt").read_text().split()
    if VENDOR.exists():
        shutil.rmtree(VENDOR)
    used = set()
    for name in names:
        text = (SOURCE / name).read_text(encoding="utf-8-sig").replace("\r\n", "\n")
        # A backtick in a file name (`Pool`1.cs`) trips shells.
        target = name.replace(COMPILER, "").replace(SHARED, "").replace("`1", "T").replace("`2", "T2")
        path = VENDOR / target
        path.parent.mkdir(parents=True, exist_ok=True)
        text = patch(path.name, text)
        used.update(re.findall(r"\b(?:Resources|SR)\.(\w+)", text))
        path.write_text(SKIP + text, encoding="utf-8", newline="\n")
    for resx, namespace, name in RESOURCES:
        (VENDOR / f"{name}.g.cs").write_text(
            resource_class(resx, namespace, name, used), encoding="utf-8", newline="\n"
        )
    print(f"{len(names)} files copied, {len(RESOURCES)} resource classes written")


if __name__ == "__main__":
    if len(sys.argv) != 2:
        raise SystemExit(__doc__)
    SOURCE = pathlib.Path(sys.argv[1]) / "src" / "Razor" / "src"
    main()
