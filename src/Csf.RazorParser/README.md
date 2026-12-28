# The Razor parser

A copy of Microsoft's Razor parser, which csf reads `.cshtml` files with. Microsoft publishes no
Razor parser a program may call: in the package it ships and in the .NET SDK every syntax type is
internal.

- **From:** [dotnet/roslyn](https://github.com/dotnet/roslyn), commit
  `a8dd230136b9707f97901fe1ace580a8f8e5eaa5`, `src/Razor/src`.
- **Licence:** MIT, `LICENSE-roslyn.txt` beside this file. csf's own licence does not apply to
  the folder `Vendor`.
- **What:** the files in `vendored-files.txt`, copied to `Vendor` by
  `scripts/vendor-razor-parser.py` with the few cuts the script lists: what reaches into the
  binding of tag helpers and into code generation, neither of which is here. One change is no
  cut (`in_place` in the script): the parser no longer copies what stands in front of each
  element, so that its time grows with the length of a page and not with its square.
  `VendorSupport.cs` is csf's own and stands in for what was cut.

Nothing in `Vendor` is edited by hand, and csf does not format it: each file starts
with the marker `// @csformat-skip`.

## To renew it

```bash
git clone --filter=blob:none https://github.com/dotnet/roslyn
git -C roslyn checkout <commit>
scripts/vendor-razor-parser.py roslyn
```

Then write the commit above. A cut whose text is not found stops the script; a file the new
version needs shows as a compile error and goes into the list. The tests that hold csf's reading
of a view to the SDK's own Razor compiler are `ViewCompilerTests` in `test/Csf.GoldenTests`.
