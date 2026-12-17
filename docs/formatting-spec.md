# `csf` — high-performance opinionated C# / Razor formatter — design

**STATUS (2026-12-16):** live — the normative format reference: § 4 is what the golden tests encode and the code cites it by section; of the two parts marked _Deferred_ below, daemon mode has since shipped (`Csf.Daemon`, csf's default path; see the archived daemon specs) and Razor has not (no `Csf.Razor` project; `FileDiscovery` finds `.cs` only).

**Status**: design v1 — **implemented for C#.** This document remains the normative format reference: § 4 is what the golden tests encode. Razor and daemon mode are designed here but **not yet built**; those sections carry a _Deferred_ marker.
**Date**: 2026-05-08 (design) · last reconciled with the implementation 2026-05-23.
**Author**: Leah Harper
**Target audience**: implementers and maintainers. § 4 is the citable spec; §§ 5–9 describe architecture, some of it aspirational (watch for _Deferred_ markers).

---

## 1. Goals & non-goals

### Goals

- **Opinionated**: there is one correct format. No user-tunable formatting options.
- **High performance**: must run on large solutions (5 000+ files) with sub-30s wall time. (A daemon mode for IDE save-on-format under 5 ms round-trip is designed in § 9 but **Deferred** — not yet built.)
- **Aggressive rewrites**: the tool is not a pure-whitespace formatter; it does mechanical code-mods (LINQ→method, switch→expression, `var`↔explicit, member reordering, rename-locals, alphabetize, invert-`if`, `Async`-suffix, `is null` rewrite, …).
- **File types**: `.cs`, `.csx` (implemented). `.cshtml`, `.razor` are **Deferred** — designed in the Razor spec, not yet built.
- **Trustworthy**: never emits broken code. Every output round-trip-parses. Errors fail loud; original file is never lost.
- **NativeAOT**: ships as a single native binary (~30 MB) with no runtime dependency on installed .NET SDK.

### Non-goals

- **Configurability**. No config file. No `.editorconfig` respect (deliberately — it would defeat the purpose). The only opt-out is per-source `// @csformat-skip` markers.
- **Linting** beyond what mechanical formatting catches. (Use Roslyn analyzers for that.)
- **Cross-language formatting**. C# (and C# inside Razor) only.
- **Editor plugins** in v1. The binary itself ships first; plugins follow.

---

## 2. Language & runtime

**Language**: C# 12 on .NET 9 LTS, compiled with NativeAOT.

**Why C# (and not Rust/Go/etc.)**: Roslyn is the only complete C# parser. Reproducing it would be a multi-year project. Roslyn is a .NET library, so consuming it natively means writing the formatter in .NET. NativeAOT closes the perf gap with Rust/Go for cold-start CLIs.

**Why .NET 9 LTS**: stable AOT support; extensive workspace-loading APIs; future-proof through 2027.

**Why NativeAOT**: <50 ms cold start (vs ~200 ms for JITted .NET); single-binary distribution; no JIT warmup; no reflection-based init.

---

## 3. Architectural approach

### Considered

| | Approach | Pros | Cons |
|-|-|-|-|
| **A1** | Roslyn → SyntaxRewriter pipeline → Doc IR → Renderer (Wadler/Hughes pretty-printer) | Battle-tested algorithm; clean separation between rewrites and layout; "fits-or-chop" trivial | Most upfront infrastructure |
| **A2** | Token-stream emitter (state-machine) | Less infrastructure; fast | Hard to express width-budget decisions; nested constructs awkward |
| **A3** | Trivia-only `CSharpSyntaxRewriter` round-trip | Most Roslyn-native | No global width budget; ends up needing a parallel Doc IR anyway |

### Chosen: **A1**

Two phase-separated concerns:

1. **Rewrites** — correctness operations (semantic-aware via `SemanticModel`).
2. **Layout** — a Wadler/Hughes Doc IR + a single rendering algorithm with a width budget.

Each can be tested, profiled, and evolved independently.

### Workspace mode

Default: load `.sln` / `.csproj` for full semantic-rewrite power. Fall back to file-only mode automatically when no project is found. `--workspace-strict` flag fails loud on workspace load errors instead.

**Language version** (2026-12-14). A rule that writes newer syntax runs only where every compilation of the file allows it, so a project that targets several frameworks gets what the oldest of them compiles. The version is MSBuild's evaluated `LangVersion` for each framework; when evaluation fails, the project file's, else an ancestor `Directory.Build.props`'s, else the SDK's default for the framework (7.3 for net4x, netstandard2.0 and netcoreapp2.x; 8 for netstandard2.1 and netcoreapp3.x; 9 for net5.0; from net6.0 the major plus 4, capped at the newest version Roslyn knows). `default` is the compiler's latest major version, not the framework's default. Until then csf held a multi-target project to its newest framework's version, and wrote a file-scoped namespace its netstandard2.0 build rejects (CS8370).

csf also reads each file at the version of the compilation it binds the file in (its project's newest framework), and the semantic pipeline's rebind after each rule, unused_private_member's after each removal, and the TODO-tagged tree keep that version. Until then every file was read at Roslyn's default, the newest. C# 14 changed what some older code means: `field` in an accessor is the property's backing field, and a call on an array can take a span overload. So in a C# 13 project csf deleted a field named `field` that accessors read (CS0103), a cast they need (CS0266), and an overload only the C# 13 build calls (CS1929), and dropped a `!` the build needs to stay free of warnings (CS8603).

The rules that check every framework of the file's project (redundant_cast, redundant_null_forgiving and unused_using; § 6) read it at each framework's version as well. Roslyn reads all the trees of one compilation at one version, and the version decides what some text is: a tree parsed at C# 15 and bound at C# 13 still reads `field` in an accessor as the backing field. So another framework's compilation binds the file's text parsed again at its own version (`CompilationVersion`, once per tree and version), and a rule asks it about a node's counterpart there, the node with the same span and kind; where there is none, the rule proves nothing under that framework. Reading every framework at the newest, csf removed a cast, a `!` and a using that a net9.0;net11.0 project's net9.0 build needs (CS0266, warning CS8603, CS1929).

A file that does not parse at its version (a C# 14 `extension` block in an `#else` its build turns off) is parsed at the newest to be formatted, and no semantic rule touches it: bound at any version, the newest parse reads `field` in an accessor as the backing field, and csf removed a cast such a file's C# 13 build needs (CS0266). The branch passes of § 4.14 bind nothing and parse at the newest.

---

## 4. The format spec — what the formatter produces

This section is the *normative* part of the document. Implementations MUST honor every rule below.

### 4.1 File-level

| Concern | Rule |
|---|---|
| Encoding | `utf-8-bom` for `.cs`, `.csx`, `.razor`, `.resx`, `.csproj`, `.props`, `.targets`, `.cshtml`. Plain `utf-8` for everything else. |
| Line endings | `LF` (`\n`) only. CRLF gets rewritten. |
| Final newline | Exactly one `\n` at EOF. |
| Trailing whitespace | Always stripped, including from blank lines. |
| Consecutive blank lines | Maximum 1 (collapse runs). |

### 4.2 Indentation & line width

| Concern | Rule |
|---|---|
| Indent unit | `.cs` / `.csx`: **4 spaces**. `.cshtml` / `.razor`: **2 spaces**. |
| Tabs | Forbidden (everywhere). |
| Max line length | **80 columns**. |
| Wrap bias | When in doubt, **wrap (vertical > horizontal)**. |
| Alignment | No column alignment of args/params/dots. Indent under the opening token only. |

### 4.3 Wrap policy (the consequential one)

| Construct | Rule |
|---|---|
| Method/ctor signatures (parameters) | **chop_always** when ≥ 1 item. Empty `()` stays inline. |
| Method/ctor invocations (arguments) | **chop_always** when ≥ 1 item. Empty `()` stays inline. Within a chopped list, a SINGLE accessor argument (`parameter.value` — one member-access link) renders inline on its line; `parameter.value1.value2` chops per link (ruled 2026-08-28, #305). |
| AttributeArgumentList (`[Foo(arg1, arg2)]`) | **chop_always** when ≥ 2 args (ruled 2026-08-28: a single-argument attribute — `[Collection("x")]` — stays inline). Empty `()` stays inline. Empty `[Foo]` (no parens at all) stays inline. |
| Object/collection initializers `{ … }` | **chop_always** when ≥ 1 element. Empty `{ }` stays inline. |
| Collection expressions `[ … ]` | **chop_always** when ≥ 1 element. Empty `[]` stays inline. |
| Generic type args `<T>` | **fits-or-chop** (inline when fits in 80; else each on its own line). |
| Tuple types & literals | **chop_always** when ≥ 2 items. |
| Tuple deconstruction (`var (a, b) = …`) | **chop_always** when ≥ 2 items. |
| Inheritance list (`: A, B, C`) | chop_always. |
| `where T : …` constraints | each on its own line indented +4. |
| Compound `if` / `while` / `do` clauses (`a && b` etc.) | **chop_always** even at 2 clauses; operator at line start. |
| `&&` / `\|\|` / `??` chains in every other statement position — `return`, assignment / declaration RHS, expression statements, initializer member assignments, lambda bodies, `for` conditions | **chop_always** even at 2 clauses; operator at line start. Parity with the row above (#303, ruled 2026-08-27). EXCEPTION — the small lambda (final ruling same day): a lambda body with exactly ONE binary operator whose sides are each at most one property deep (`x => x.A && x.B`) stays inline; more operators or a deeper operand wraps. Arithmetic / relational / bitwise binaries keep the 2-operator wrap rule. |
| Assignments / initialized declarations (`=`, `+=`, `??=`, …) | **chop_always**: the operator opens its own continuation line (operator at line start), regardless of width — `var path` ⏎ `= Resource;`. Confirmed as intended house style 2026-08-27. `for`-header internal statements included, EXCEPT a trivial initializer — `var i = 0` / identifier / signed-literal atom — which keeps its clause on one line (both ruled 2026-08-27); a collection-expression RHS keeps `=` inline and opens `[ … ]` below. `using` directives (plain, `static`, and alias `using X = Y;`) never wrap — one line at any length (#299; reaffirmed 2026-08-27). |
| Static call heads (`Type.Method(args…)`) | An ARGUMENT-BEARING static method invocation splits after the type — `Factory` ⏎ `.Create(1, 2)` — like a value link (ruled 2026-08-28: the glued `Type.Method(` head "looks weird"). Zero-argument calls (`Guid.NewGuid()`, `Console.WriteLine()`) and type-receiver accessors (`Locale.EnGb`) are value atoms and stay inline. |
| Value atoms in argument / initializer positions | The atom set — literal, identifier, `default`, `typeof`/`sizeof`, a SINGLE accessor (`parameter.value`), a zero-arg 1-link static call, `nameof(x)` — renders inline where it is an argument or an initializer member value. Object/array-initializer members follow the ARGUMENT rule (ruled 2026-08-28): `X = 1` / `Name = w.Name` / `Stamp = Guid.NewGuid()` stay inline; any deeper value splits at `=` (`Inner` ⏎ `= new Inner { … }`); a collection-expression value keeps `Member = [` with the block below. An atom member too long for its line splits at `=` as a deeper value does, the atom kept whole (2026-12-12, wrap to 80). |
| Compile-time operators (`nameof`, `typeof`, `sizeof`, `default`) | ATOMS, never wrapped: `nameof(x)` renders inline everywhere and never triggers an outer list's complexity chop (ruled 2026-08-28). `typeof`/`sizeof`/`default` are their own syntax kinds and already render inline. |
| Interpolation holes (`$"…{expr}…"`) | **Never wrap**: a hole stays on one line, as the string it sits in, at every language version — a long hole is a long string, with no break point. Until 2026-12-12 csf chopped holes in C# 11+ code (`$"rate {row` ⏎ `.Rate:P1}"`). A hole the author wrote across lines (C# 11+) is laid out as code. |
| Chop-always through wrappers (`(a \|\| b)`, `!(a && b)`, ternary conditions) | The `&&`/`\|\|`/`??` chop looks THROUGH parentheses and unary `!` — `return (!a \|\| b);` and `if (!(a && b))` chop the inner compound with the wrapper preserved (layout only; parens are never rewritten away). A ternary whose `?`/`:` arms chop also chops its multi-clause condition (first operand on the current line, continuations at +1). Ruled 2026-08-28 (#305). |
| Flat-preferring positions with complex arguments | A `=`-clause / property-initializer value whose argument list contains a structurally COMPLEX argument — an invocation that itself takes arguments, an object creation, a collection expression, or a block-bodied lambda — routes through the visitors and chops one argument per line. All-simple argument lists (identifiers, literals, shallow member access, argument-free calls) keep the flat render while the line fits, and otherwise route through the visitors too (2026-12-12, wrap to 80; until then at any width). So does every position csf keeps on one line: `if`/`while` conditions and the operands of a chopped one, expression bodies, `when` clauses, `case` labels, catch filters, `yield return`, foreach collections, `using`/`lock` headers, and `throw` and `ref` expressions; a type test (`is`, `as`) breaks inside its left operand, the type staying after the operator; code holding a comment or a directive, and code in an interpolation hole, stay flat. Property initializers (`{ get; } = …`) were previously always flat-text. Ruled 2026-08-28 (#305). |
| A comment after an expression's last token | Printed once, where its line ends. A list that lays the expression out as an item (arguments, attribute arguments, initializer and collection elements, switch arms, enum members, an enclosing binary's operands, a ternary's condition and first branch, a chopped condition's operands) puts it after its own separator; anywhere else the expression's own layout ends with it, an assignment's on its right side, as in a declaration. After a `//` comment the code that followed on its line (a `;`, a `)`, a `:`) goes on the next line, one level in from the line its clause starts on: `return value // note` / `    ;`. Until 2026-12-13 a wrapped binary printed it as well as the list around it, twice, and every other expression printed it nowhere when no list did; either way the round-trip check refused the file. |
| Flat-island parity (ruled 2026-08-28) | The wrap rules apply in EVERY expression position — no flat-text islands. Specifically closed: a switch-arm or `case` `when` filter chops a compound `&&`/`||` condition by its shape, as an `if` condition does, and keeps any other condition on one line while it fits (2026-12-13; until then a filter chopped any condition the visitors wrap, `when item` above `.IsReady`); a `foreach` header chops a wrapping collection expression (closing `)` hugs the last line); operands of an already-chopped `if`/`while` condition route through the visitors when they wrap (EXCEPT a logical sub-group — `(a && b) \|\| c` still chops at the top operator only, preserving precedence grouping); anonymous-object member values get the same body-level chop as object-initializer members; an enum member's value and a parameter's default value stay on their line while it fits, and one too long for it goes after `=` on the next line, one level in, laid out as an initialized declaration's value is (`A | B | C` chops; 2026-12-13, wrap to 80; until then they stayed flat at any width). |
| Chain chop stays maximal | Reviewed against lambda-heavy mapper classes 2026-08-28 and CONFIRMED: short chains (`context.Mapper.Map(...)`, `selected.ForEach(...)`) and shallow member-access arguments chop per the standard per-link rule; no small-chain inline exception exists. |
| Pattern with property sub-patterns | **chop_always** when ≥ 1 sub-property. |
| Switch expression arms | always one arm per line; `=>` at line end when the result wraps. A result that wraps by its shape (a chain, a compound condition) goes on the next line one level in; any other result stays on the arm's line when that line fits in the width, and otherwise goes there too. A result that breaks by its shape (a call whose arguments chop, an initializer) is judged by its first line, `pattern => Head(` (2026-12-12; until then it kept the arm's line however long). After a `when` clause that breaks, the result stays after `=>` on the clause's last line only when all of it fits there, and otherwise goes on the next line one level in (2026-12-12). A `when` clause (her ruling, 2026-12-13) stays on the pattern's line while the arm fits there through the result's first line; else it starts the next line, one level in, while that line fits so; else it stays on the pattern's line with the result below while that line fits up to `=>`; else it starts the next line with the result below; a condition too long even for a line of its own breaks on the pattern's line, since moving it gains nothing. A compound condition stays on the pattern's line while its first operand fits there, and moves with its operators one level deeper. A `case … when …:` label too long for its line places its clause the same way. |
| Switch *statement* cases | always wrap case body in `{ }`; `case` indented +4 from `switch`; body +4 from `case`. Except where braces would hide a name (2026-12-13): the sections share one scope, so a local, `const`, local function, label or top-level pattern / `out var` variable that one section declares and another section or any case label uses (a `when` clause included) keeps the switch as written, unless the local can move above the switch unchanged in meaning: one variable, a type that is provably not a ref struct (predefined, array, pointer, nullable or tuple syntax, or a named type the compiler binds to a type that is not a ref struct; an unresolved type or a type parameter does not count), no `const`/`scoped`, no array initializer or `stackalloc`, the switch in a block, and the name nowhere else in that block. Until 2026-12-13 csf braced such switches and hoisted locals from nested blocks, writing code that did not compile or that silently meant something else. |
| Razor multi-attribute element | **Prettier-style**: tag name on its own line, attrs at +2, close (`>` or `/>`) on its own line. |

### 4.4 Chained calls

- `.`-chains and `?.`-chains: **chop_always** when ≥ 2 calls.
- Dot is **outdented** (sits one level out from the body indent).
- Identical treatment for `?.` — including a null-conditional assignment
  (`a?.b.c = x`, which Roslyn nests the assignment inside the conditional access):
  the chain chops per link and the `=` takes its continuation line
  (implemented 2026-08-27, #303 ruling 2).
- A single `.Member` link chops when its receiver is a value and stays with a type
  (`Guid.NewGuid()`, `CrewPositions.Pilot`). The semantic model decides; a name it does
  not resolve counts as a type when it starts with a capital. A name that is also its
  variable's type's name (C# "Color Color") needs that type resolved to be told apart:
  when it does not resolve, as when a file is formatted without its project, the model
  reads every member as the variable's (`CrewPositions` above `.Pilot`). The name then
  counts as the type only where C# leaves no other meaning: where only a constant can
  stand (a parameter's default value, an enum member's or constant's value, an
  attribute's argument, a `case` label, a pattern), where an instance variable cannot be
  reached (static code, an initializer, a constructor's `: this(...)` or `: base(...)`),
  and in the variable's own initializer or getter. Elsewhere it is the variable
  (`HttpContext.User` chops), as the model reads it (2026-12-13).

### 4.5 Braces, statements, control flow

| Concern | Rule |
|---|---|
| Brace style | **Allman** everywhere. |
| `if`/`else`/`for`/`foreach`/`while`/`do`/`using`/`lock`/`fixed`/`try`/`catch`/`finally` | Braces required, even single-statement bodies. |
| `do { … } while(…)` | `while` on a new line after `}`. |
| Empty method/ctor body | inline `{ }` (the only single-line block exception). |
| Empty type body | inline `{ }`. |
| `: base(…)` / `: this(…)` initializer | own line below ctor signature, indented +4. |
| `return` / `throw` / `break` / `continue` | 1 blank line before and after. |
| Single-statement single-line if/return | forbidden — always Allman. |

### 4.6 Members & types

| Concern | Rule |
|---|---|
| Namespace | **file-scoped only** (`namespace X;`); block form rewritten. The name always stays on one line, at any length, like a `using` directive; a name the source broke across lines is joined (her ruling 2026-12-12: consistency and readability, since a chopped namespace adds visual noise and detracts from reading the code). |
| Usings | **outside** the namespace, **before** it. |
| Top-of-file order | header comment / `#nullable` / 1 blank / using blocks / 1 blank / `namespace X;` / 1 blank / first type. |
| Using directive layout | 4 blocks separated by 1 blank: `global using` (System.* first, alpha) / `using` (System.* first, alpha) / `using static` (alpha) / aliases (alpha). |
| Method bodies | block-bodied only. No `=> expr;` for methods/ctors/operators/indexers. |
| Property bodies | expression-bodied allowed. **`=>` ALWAYS on a new line** (even when it would fit one line). |
| Indexer bodies | same rule as properties. |
| Accessor bodies | expression-body allowed; **`=>` ALWAYS on a new line** (e.g. `get\n    => _x;`). Block bodies use Allman. |
| Auto-property | inline `{ get; set; }`. |
| Declaration names | A field, property, event, parameter or local whose type and name do not fit one line puts the name on the next line, one level in; a type too long by itself chops its `<...>` list (a list of 2+ items only: a 1-item list never chops) or its tuple type `(A First, B Second)` (her ruling 2026-12-13: "chop it like other lists of 2 or more items, with the name below"), and the name goes one level deeper than the items (her rulings 2026-12-12; locals 2026-12-13); a list or tuple nested in one chops in its turn, only if its line still does not fit. What continues the name's line on a line of its own, `= value` or `=> body`, goes one level deeper than the name (her ruling 2026-12-13: "that = should be indented to the right more for the name"); an accessor block's braces stay at the declaration's indent. The type and name stay on one line while they fit, the value going below instead, and a parameter default that fits stays beside the name. A plain `var` never moves its name (below it the name would start where it starts beside it); a header with a comment between its type and name is kept as written; a method never breaks before `(`. |
| Parameter attributes | A parameter whose line passes 80 puts its attribute lists on a line of their own above it, at its indent (her ruling 2026-12-13: an inline attribute that pushes a parameter past 80 goes on its own line above it), in every parameter list: methods, constructors, primary constructors, records, lambdas, delegates. Lists too long together go one per line; while they fit they stay glued on one line, as written. The rest of the parameter is then laid out as a declaration name is (above). A parameter that fits keeps its attributes beside it; one with a comment between its attributes and its type stays as it was. |
| Modifier order (canonical, formatter rewrites to this) | `public`, `internal`, `protected`, `private`, `virtual`, `extern`, `override`, `abstract`, `new`, `static`, `async`, `sealed`, `unsafe`, `volatile`, `readonly`, `file`, `required`. |
| Explicit access modifier | always added when omitted (types get explicit `internal`; members get explicit `private`). |
| Attributes | each on its own line. No `[A][B]` inline. |
| Enum members | one per line. |
| Trailing comma | required on every multi-element list (multiline AND single-line). |
| `KEEP_USER_LINEBREAKS` | OFF — formatter re-derives all line breaks deterministically. |

### 4.7 Member ordering inside a type

1. **Kind groups in this order**: `const` → `static readonly` → fields → ctors (arity asc) → finalizer → events → properties → indexers → methods → operators → conversion ops → nested types.
2. **Within each non-method kind**: alphabetical by name, except where the order is part of what the code does:
    - Dependency detection: skip reorder where a member's initializer references a sibling.
    - **Initialization order.** Field, auto-property and event-field initializers run in the order written: the static ones when the type is first used, the instance ones in each constructor. An initializer that may run code (a call, a constructor, a property, a user-defined operator, or a read of another type's member) keeps its place among the others in its sequence. Initializers between two such initializers still sort among themselves. If keeping that order would put a member in another kind's group, the type is left as written.
        - Runs no code: literals, `default`, `typeof`, `sizeof`, `nameof`, `null!`, a lambda (making the delegate runs none of its body), a constant (a `const` field or an enum member, of any type), a member of a built-in type (`string.Empty`), and operators, built-in casts and arrays over those, when the value converts to the member's type by the language's own rules: a user-defined conversion is a call.
        - When the project loads, csf decides this from the compiled code, which shows each value's type and its conversion to the member's type, under every target framework that builds the file. The proof comes from the whole project, not from the files a run is given, so a hook that formats the staged files orders a type as a check over the repository does.
        - Without a project the test is syntactic, and counts as code what it cannot see through: a conversion to a type that is not built in (`null!` into a class, `typeof(...)` into `Type`) and a read of another type's member (an enum member, a constant).
        - `new()` and `[]` count as code in both, since the constructor or collection builder may be user code.
    - **Layout.** A struct lays out its instance storage in the order written, as does a class marked `[StructLayout(LayoutKind.Sequential)]`. Instance storage means fields, event fields, auto-properties and properties that use `field`. When the sort would move it, the type is left as written. `LayoutKind.Auto` and `LayoutKind.Explicit` types sort.
3. **Within methods**:
    - Externally-visible methods (any access != strictly `private`) come first, alphabetical.
    - Private helpers follow the **newspaper rule**:
        - A helper called by exactly one exposed method appears immediately after that method.
        - A helper called by ≥ 2 exposed methods appears after the **lexically last** exposed caller; one that reaches it through other helpers counts as a caller.
        - Recursive: a helper's own private helpers follow it; one that several helpers use follows the last of them.
        - Orphan privates (called by no one) at the end of the methods section, alphabetical, each followed by its own helpers as above.
    - A method that overrides or implements another orders like any other method: moving a declaration changes no call, so whether the member it overrides or implements resolves plays no part.
    - A method uses a helper when it calls it or passes it as a method group (`items.Where(IsValid)`, `Changed += OnChanged`); a name inside `nameof` is not a use. A use the compiler cannot bind to one method (an argument whose type does not resolve) counts for each private method it could be.
4. **Local functions**: placed inside their containing method body in **first-use order** (newspaper rule applied locally).

### 4.8 Blank lines

- Between members: **0 if the preceding member has no value/initializer/body** (bare field, bare event, abstract method declaration); **1 otherwise**.
- 1 blank around single-line auto-properties / single-line local methods.
- 1 blank before block statements; 1 blank around control-transfer (`return`/`throw`/`break`/`continue`).
- 1 blank before single-line comments.
- Maximum 1 consecutive blank anywhere.

### 4.9 Operators, expressions, parens

- Wrap binary / `=` / `?:` / `=>` (in property and accessor positions) at **line start**.
- Outdent dots, commas, and binary operators when chains wrap.
- Remove redundant parentheses (arithmetic, relational, other binary operators).
- Standard C# spacing: no space inside `()`/`[]`/`<>`; single space around all binary operators; no space after unary; space after `,` and `;`; space around `=>` everywhere; space inside `{ … }` of object initializers.

### 4.10 Lambdas

- **No parens around un-typed single arg** (`x =>`, not `(x) =>`).
- Multi-statement body uses block form. Single-statement uses expression form.
- **Lambda `=>` always at line END; body always wraps to next line at +4** — for both block bodies AND expression bodies. The expression form does not stay inline even when it would fit; this is for consistency with switch-expression arms (§ 4.3) and to keep `=>` placement uniform.
- **A parameter list too long for its line chops as a method's does** (her ruling 2026-12-13): one parameter per line one level in, `) =>` ending the last; the body keeps its place, at the parameters' indent, as a method's `=>` line is. What comes before the list (attributes, modifiers, a return type) stays on the first line. A list holding comments chops as a method's does, each comment where it was, and one with a line comment never stays on one line; a list holding a directive is kept exactly as written. This holds whatever the body, one that stays on its line too (`(...) => 1`): after a line comment or with a directive the body goes below. A comment or directive elsewhere in a lambda whose body stays on its line (after its `=>`, inside its body) keeps the lambda as written.
- **A lambda's attributes stay on its line** (`[Authorize] () => "secret"`): a lambda is an expression, so its attribute lists do not take lines of their own as a declaration's do.

> **Note on `=>` direction.** Property and accessor `=>` is always at line **start** (newline *before* `=>`, see § 4.6). Lambda and switch-arm `=>` is always at line **end** (newline *after* `=>`, see § 4.3 and this section). The two rules look symmetric but go opposite directions — this is intentional: properties/accessors are *declarations* (the name is the anchor), lambdas/switch-arms are *expressions* (the input is the anchor).

### 4.11 Naming

| Symbol kind | Rule |
|---|---|
| Class / struct / enum / record / delegate | PascalCase. |
| Interface | `I` + PascalCase. |
| Type parameter | `T` for single; `T`-prefixed PascalCase for multi (`TKey`, `TValue`, `TResult`). |
| Method (any access) + local function | PascalCase. |
| Property / event | PascalCase. |
| Public / protected / internal field | PascalCase. (Rare; consider rewrite to property.) |
| Private field (instance + static, with or without `readonly`) | `_camelCase`. |
| Constants (any access) | PascalCase. |
| Method parameter | camelCase, no prefix. |
| Local variable + lambda parameter | camelCase, no prefix; subject to rename-to-camelCase-of-type rule (§ 4.13). |
| `Task`/`ValueTask`/`IAsyncEnumerable`-returning method | `Async` suffix enforced (rewrite). Public methods get a warning instead of a rewrite. |
| Boolean property/field/method | `Is`/`Has`/`Can`/`Should` prefix enforced (rewrite). Public symbols get a warning instead. |
| Test method | exempt from PascalCase rule (allow `Method_Scenario_Expectation` form) when class ends with `Test`/`Tests`/`Spec`/`Specs` or method has `[Fact]`/`[Theory]`/`[TestMethod]`. |
| Acronyms in identifiers | .NET runtime convention: 2-letter acronyms ALL CAPS (`IOReader`, `IPAddress`); 3+ Pascal (`HttpClient`, `UrlBuilder`, `JsonReader`); camelCase: 2-letter all lower (`ipAddress`), 3+ keeps internal case (`httpClient`). |

### 4.12 Mechanical rewrites

The `Sem` column marks rewrites that require a `SemanticModel` (and therefore a loaded workspace). In **file-only** mode, `Sem` rewrites become *warnings* instead of rewrites; the formatter notes what would change and emits to the user without modifying the file.

| Rewrite | Sem | Rule |
|---|---|---|
| LINQ query syntax → method syntax | ✅ | Always; fall back to query syntax for transparent-identifier patterns that can't be mechanically rewritten. Also kept (2026-12-14): a degenerate query, `from x in e select x`, which is `e.Select(x => x)`, a new sequence and never `e` itself; and a query whose range variable has a type, `from int x in e`, which reads `e.Cast<int>()`. Until 2026-12-14 both became `e` alone: `query is List<int>` turned true, a cast that threw no longer did, and `from int x in boxes where x > 1 select x` over an `object[]` became code that does not compile. |
| Switch statement → switch expression | ✅ | When every case is a single assign or `return`. |
| `var` ↔ explicit type | ✅ | `var` whenever Roslyn's inferred type matches the declared type; explicit when intentionally widening to interface / `object` / `dynamic`. |
| Strip `this.` qualifier | ✅ | When redundant. Kept only when shadowing makes it required. |
| Strip `base.` qualifier | ✅ | When the bare name binds to the same member. Kept on a member a class below the call can still override (virtual, abstract, or an override not sealed: a method, property or event) unless the calling class is sealed or a struct: `base.M()` calls the member it names, a bare `M()` the override in the object's run-time type. Until 2026-12-14 it went whenever the bind matched, so `base.Sound()` in `Dog` became `Sound()` and a `Puppy` ran its own override. |
| `x = x OP y` → `x OP= y` | ✅ | When the target is a name or a chain of names, the same on both sides. Not when `x OP= y` would call a user-defined compound assignment operator (C# 14 `operator +=`, `operator checked +=`, …, on the type, a base, an interface a type parameter is constrained to, or in an extension block), as the compiler binds it at that spot: such an operator changes x in place where `x = x OP y` makes a new value, and an alias of x sees the difference. Until 2026-12-14 the fold was made, so `tally = tally + 5` on a `Tally` with `operator +=` left an alias at 1 before csf and moved it to 6 after. |
| `== null` / `!= null` → `is null` / `is not null` | — | Always. |
| String concat (`+`) → string interpolation (`$"…"`) | — | Only where the merged string fits on its line (her pick 2026-12-12): a merge whose line comes out past 80 is not made, and the concatenation keeps its pieces and breaks before each `+`. Never when a literal piece holds `{` or `}`, so a logging template keeps `{Count}` rather than `{{Count}}`. Until 2026-12-12: always. Only when every piece that would become a hole formats there as `+` formats it (2026-12-14): `+` calls `ToString()`, a hole `ISpanFormattable.TryFormat` or `IFormattable.ToString(null, null)` when the value has them. So a piece is folded when its type is a string, char, bool, built-in number, decimal, enum, `DateTime`, `DateTimeOffset`, `TimeSpan`, `Guid`, `DateOnly` or `TimeOnly` (each tested in de-DE: same text both ways), a nullable one of those, or a struct or sealed class implementing neither interface; `object`, an interface, a class not sealed or a type parameter keeps the concatenation, as it may hold anything at run time. Until 2026-12-14 any piece was folded, so a `Money` whose `ToString()` said "plain" and whose `IFormattable.ToString` said "formatted" printed `xformatted` after csf. |
| Re-cut a string already in `+` pieces | — | Where csf's indent puts a piece past 80 (her question 2026-12-12: be aware of the new indent when deciding where to trim). The words that no longer fit move on: to the start of the next piece when the source cut the two between words (a space at the cut) and the next piece goes on with the same text line, else into a new piece, so a cut the source made inside a word (between two HTML tags, before a path's next part) or at a line break stays where it is. A string with its own line breaks (`\n`) is cut only at them, a line to a piece, each break kept on the side of the cut the source's pieces keep it (the end of a piece, or its start when the pieces open with their breaks), and no piece is left holding nothing but a line break; any other between words, never in the indent that opens a text line. Words handed to the next piece are cut as late as the line allows, so the source's cuts move least; words that need a new piece are cut near an even share, so no piece is left with a word or two. A string not in pieces is never cut and no two pieces are joined; verbatim and raw pieces, and everything after the chain's first operand that is not a literal, stay as written; a chain with a comment or directive among its pieces is left alone; a re-cut is kept only when fewer of its lines run past 80, none further, and its value is unchanged. `csf_rule_recut_string_pieces = false` turns it off. |
| Long regular string > 80 cols → raw string `"""…"""` | — | Only where it drops escapes (her ruling 2026-12-13): the literal holds a `\"`, `\\` or `\'` escape and no other. A plain string stays as written (a raw one would add four quotes and nothing else), and so does one with a `\u`, `\U` or `\x` escape, which the raw form would write as the character itself, perhaps an invisible one. A value with a control character, or that starts or ends with `"`, stays too: a single-line raw string cannot hold it. Until 2026-12-13 every such string over 80 turned raw. |
| Re-indent raw string content | — | To match enclosing scope. |
| `#region` / `#endregion` | — | Stripped always. Members keep order/visibility; markers go. |
| Inversion of nested `if` | — | Recursive: if the entire body of an `if` is the function remainder, invert to `if (!cond) return; rest`. Apply iteratively until happy path is at minimal indent. |
| Rename locals + non-public parameters + private fields | ✅ | To camelCase-of-type. Roslyn `SymbolFinder` rewrites all references. Skip when same-type collision in scope (keep author's role-qualifier name). Don't rename public parameters or non-private fields. |
| `Async` suffix on `Task`-returning method | ✅ | Rewrite for non-public methods; warn (don't rewrite) for public. |
| `Is`/`Has`/`Can`/`Should` prefix on bool member | ✅ | Rewrite for non-public; warn (don't rewrite) for public. |
| Alphabetize call-site named args / initializer assignments / `with` expressions / attribute named-args | — | Where the sort cannot change what the code runs (2026-12-14; the notes under § 4.15 give the rule): a name binds the same in any order, but the arguments and values run in the order written, and each assignment runs its setter. |
| Alphabetize parameter declarations on **non-public** methods/ctors | — | Always. Public-parameter declarations untouched. Universal exceptions: `this` extension first; `params` and optional last; `CancellationToken` last. |
| Alphabetize using directives | — | Within each block (System / others / using-static / aliases). |
| Alphabetize switch case labels | — | Yes; `default:` always last. Skip when reordering would change behavior (fall-through chains). |
| Reorder type members | — | Per § 4.7 (kind-grouped + newspaper). Member-order rewriter does not need `SemanticModel` for kind grouping; it does need it for the newspaper rule's call-graph analysis. ✅ for that sub-rule. |
| Reorder Razor file-top directives | — | Per § 4.13 canonical order. |
| Reorder switch case labels | — | Alphabetical with `default:` last. |
| Add trailing comma | — | Every multi-element list. |
| Add explicit access modifier | — | Types: explicit `internal` if omitted. Members: explicit `private`. |
| Canonical modifier order | — | Per § 4.6 modifier order list. |
| Canonical TODO marker | — | `// todo`, `// Hack:`, `//FIXME` etc → `// TODO(@user): …`. Mixed-case normalization. |
| Trailing comment that pushes line > 80 cols | — | Lift comment to its own line above the code. |
| Strip redundant parentheses | — | Arithmetic, relational, other binary operators. Kept around a null-conditional access that is the receiver of a member access, element access, call, `!`, `++`, `--` or `?.`: unwrapped, the chain takes that operator in and skips it with the rest when its receiver is null. Until 2026-12-14 they went, so `(name?.Length).Equals(null)`, `true` for a null name, became `name?.Length.Equals(null)`, which is null. Kept too wherever the text without them would parse as something else (2026-12-14): a member whose parens changed is parsed again from its text and keeps all its parens unless that gives back the same tree, and the whole file is checked the same way last. Until then `F((a < b), c > (-d))` became `F(a < b, c > (-d))`, a call of a generic `a<b, c>` that does not compile, and `((/*c*/f))(y)` the cast `(/*c*/f)(y)`. Where only the parens stood between the expression and a word, a space takes their place: `return(x)` becomes `return x`, `(x)is string` `x is string`. |
| File-scoped namespace | — | Block-scoped `namespace X { … }` → `namespace X;`. |
| Expression-body normalization | — | Methods/ctors/operators/indexers → block; properties/accessors → expression form with wrapped `=>` per § 4.6. |
| `#nullable` directive | — | Preserved verbatim (presence/absence and value). |
| `global using` placement | — | Own block at top of file, alphabetical, above regular `using` block. |

### 4.13 Razor / cshtml / razor specifics — **Deferred** (designed, not yet implemented)

- HTML / Razor indent: 2 spaces.
- Multi-attribute elements: Prettier-style — tag name alone on a line, attrs at +2, close (`>` or `/>`) on its own line. Applies to both self-close and with-children.
- Self-close uses `<foo />` (with space).
- Razor file-top directive order (re-written if out-of-order): `@page` → `@layout` → `@inherits` → `@implements` → `@typeparam` → `@using` (alpha) → `@inject` (alpha) → `@model`. 1 blank between groups.
- `@{ … }` C# blocks: `@{` and `}` on their own lines, body indented +2; C# content inside formatted with the C# rules.
- `@section X { … }`: `{` on declaration line, body indented +2, `}` on own line aligned with `@section`.
- Razor expressions in attributes (`asp-action="@nameof(X)"`): kept inline.

### 4.14 `#if` / `#else` / `#endif`

- Directive lines themselves at column 0.
- All branches formatted by re-parsing each combination of preprocessor symbols (slower but correct). Inactive branches do not drift.
- Implemented 2026-12-12 (her ruling: format all code, inactive branches included, unless csf itself is switched off). After the default configuration (no symbols defined), csf formats the file once per symbol set that turns on a branch no earlier pass formatted: sets of the names the file's own conditions use, the fewest symbols first, then in name order. It then formats the default configuration again and repeats until a whole round changes nothing, so the output is a fixed point of every configuration. A whole-file `#if SYMBOL` wrap is formatted the same way (until then it was left unformatted, #306).
- The passes for those sets lay out the code and apply the in-place rules only. Rules that move code (member reorder, the using, named-argument and switch-case sorts, local-function placement, the namespace form) and the semantic rules follow the default configuration alone.
- A branch no set can turn on (`#if false`, `#if A && !A`) stays as written. So does a branch under which the file does not parse, or whose pass fails the round-trip check; a warning says so.

### 4.15 Off-limits markers

```csharp
// @csformat-skip                               // whole file untouched
// @csformat-skip-rule(member-order, async-suffix)  // most rules apply, named ones don't
```

- `// @csformat-skip` implemented 2026-12-12 (her ruling: csf formats all code unless csf itself is switched off). The comment goes before the file's first token, among the header comments, and may carry a note after the marker (`// @csformat-skip: vendored`). The file is left byte for byte, even when it does not parse. The parameter reorder changes no signature the file declares (either half of a partial method included) and nothing in it reaches: a call, an object creation, a constructor initializer, a primary-constructor base call, an attribute, an element access or a doc-comment cref with a parameter list (ReorderPlanner blocks them). So no other file changes for its sake. A marker below the first token, in a block comment or inside a branch that is off does not count.
- Generated files are never formatted (her ruling 2026-12-12; implemented 2026-12-12). A file is generated when `.editorconfig` sets `generated_code = true` for it or, when no such key applies, when its name ends in `.designer.cs`, `.generated.cs`, `.g.cs` or `.g.i.cs` or starts with `TemporaryGeneratedFile_`, or a comment before its first token holds `<auto-generated` or `<autogenerated` (case ignored throughout). These are the rules Roslyn applies to generated code, which the compiler's analyzers and `dotnet format` follow; `generated_code = false` makes csf format a file whatever its name or header says. A generated file is left byte for byte, like one with `// @csformat-skip`, and the parameter reorder changes nothing it declares or reaches, out-of-scope files included. Files under `bin/` and `obj/` are not even discovered.
- Each file once (2026-12-13). A directory walk enters no `bin`, `obj` or `node_modules` below the walked directory and follows no symbolic link, to a directory or to a file (git keeps a link, not what it points at); the set of files is then reduced to one path per real file, the first path that reached it, which also covers overlapping arguments and a file named through a link. A file named on the command line is always taken. On a larger codebase an npm workspace linked two project folders into `node_modules`: the walk handed csf both projects twice, and each copy formatted from its original text was written over the parameter reorder made through the real path, breaking the build.
- Files git ignores (her ruling 2026-12-13, "always robust fixes"). A directory walk skips the files git ignores, as git itself says: one `git check-ignore` per repository the walk reaches, each file asked of the nearest repository at or above it. A file git tracks is never ignored, whatever pattern matches it; a repository inside the walk (a clone, a submodule) is skipped whole when the repository around it ignores its folder; the walk never enters `.git`. The walked directory counts as named: when its repository ignores it, that repository's rules are not applied. A file named on the command line is always taken. When git cannot answer for a repository (not installed, a repository it refuses as another user's, no answer within two minutes) every file found there is taken, as before, and a warning says so. git runs without the variables that name a repository, which a git hook exports, so a pre-commit hook running csf asks each file's own repository. On a larger codebase a walk of the repository formatted eleven untracked scratch files in an ignored folder, which git could not give back.
- The parameter reorder leaves no caller behind (2026-12-14, "always robust fixes"). A signature is reordered only when csf rewrites every call to it, so these keep their order: a method the compiler calls by pattern from syntax that names no method (`Slice` for a range or a list pattern's `..`, the query operators such as `Join` and `GroupBy`, the members of an `[InterpolatedStringHandler]` type, an async method builder's `AwaitOnCompleted`); a method, constructor or indexer one of whose parameters an interpolated string handler reads arguments for (`[InterpolatedStringHandlerArgument("zone")]`), with its whole family, since C# requires each argument the handler reads to be written before the handler's own (CS8950); every method, constructor and indexer of a type a `typeof` names and of the types it derives from, since `typeof` hands the type to code that can call those members by reflection with the arguments in parameter order (a template engine's filter type, `Activator.CreateInstance`); the members of the kinds a `[DynamicallyAccessedMembers]` mark names, of a type handed to the marked type parameter and of the types it derives from (`UseMiddleware<T>()` reflects over the public methods and constructors of `T`), whereas a type reflection reaches another way (an unmarked type argument, `GetType()`, an assembly scan) is not seen and only the repository's tests can catch it; a signature any of whose calls would run two arguments in the other order once they move, where the order can matter, since C# evaluates arguments in the order they are written (`Area(reader.Next(), reader.Next())`; a constant, a lambda, `typeof`, `default` or an `out` variable moves past anything, and plain reads of fields, locals and parameters move past each other); anything code compiled nowhere could call (a file no compilation parses without an error, an `#if` branch no compilation of its file has on), read by name, with a type alias declared anywhere standing for its type, an attribute name for its class with the Attribute suffix and a `typeof` for every member of its type (a construction, an element access or a collection initializer that names nothing blocks every constructor, indexer or `Add` it could reach; a qualifier such as `A.` and a call that passes nothing do not count); and anything a file that mixes line endings declares or reaches, since csf leaves that file unchanged. A reference csf cannot rewrite blocks the family it reaches from every project, by the family's root (a method group of an override in another project counts), and a reference that binds to nothing (a call, a `typeof`, a type argument) blocks every family whose name it spells, in its own project too. The callers are looked for in every solution above the formatted files that lists their projects and in every project of the repository that project references connect to those, listed in a solution or not. A caller outside the formatting scope is written with only the call-site edits, in its own line endings, and it is written even when a file in scope fails.
- The call-site sort changes nothing the code runs (2026-12-14, "always robust fixes"). A name binds the same in any order, but C# evaluates arguments and initializer values in the order they are written, and runs each initializer assignment's and attribute property's setter in turn. Sorting by name changed what programs computed, each shown by a program built and run before and after the sort: named arguments, initializer values and `with` values that run code; initializer setters that write another member; an attribute's setters that do; a virtual property a derived record overrides, set through `with` on a base reference; an indexer target (a dictionary keeps the order it is filled in); nested initializers, which run the setters of the members they reach. An attribute's property settings sorted ahead of a named constructor argument did not compile (CS1016), nor did a call whose interpolated string handler reads another argument, sorted ahead of it (CS8950: `Write(zone: 7, message: $"at {2}")` with `message` marked `[InterpolatedStringHandlerArgument("zone")]`). The sort now needs the semantic model and runs as the rule `alphabetize_call_sites`, after every other semantic rule. Named arguments sort when the call binds (so every conversion an argument goes through is known), no parameter of the method it binds to is one an interpolated string handler reads arguments for, and no two arguments that swap can matter to each other: one of them is inert (a constant, a lambda, `typeof`, `default`, an `out` variable) or both are free of side effects (the rule the parameter reorder uses). An object or `with` initializer sorts when every target is a field or an auto-property declared in source that is not virtual, abstract or an override and has no `#if` in or before its declaration, no value is a nested initializer, and the values pass the same rule; an indexer target keeps its order. An attribute's named constructor arguments are constants and sort among themselves; its property and field settings sort among themselves when every target is a field or such an auto-property, and always after the constructor arguments. The rule assumes no constructor hands out the object it builds before its initializer has run. A list with a comment among its items keeps its order too: the sort moved the items and left each comment on its line, beside another item (on the larger private codebase main did that to 6 comments in 5 initializers). A comment above an item counts, since it may head the items that follow, and so does one after the last item on its line when the items take more than one line; a comment after a call that takes one line speaks of the whole line, and one inside an item moves with it.
- `// @csformat-skip-rule(…)` is not built yet; `.editorconfig` keys (`csf_rule_*`, `csf_reorder_members`, `csf_reorder_parameters`) switch rules off per directory meanwhile.

---

## 5. Project layout

```
csharp-formatter/
├── src/
│   ├── Csf.Domain/          ← Doc IR types + spec constants (SpecConstants: line=80, indents, …)
│   ├── Csf.Render/          ← Doc IR → text (Wadler/Hughes algorithm)
│   ├── Csf.Io/              ← read/write, BOM-aware encoding, git blame
│   ├── Csf.Layout/          ← SyntaxTree → Doc IR, AND every per-file rewrite:
│   │   ├── Rewriters/            ← syntactic rewrites: alphabetize (usings / switch
│   │   │                            cases), modifier order, member reorder, trailing
│   │   │                            comma, region strip, file-scoped namespace, explicit
│   │   │                            access, TODO author tag, attribute split, …
│   │   └── Rewriters/Semantic/   ← SemanticModel-backed rewrites: var↔explicit, invert-if,
│   │                                is-null pattern, LINQ→method, switch→expression, rename
│   │                                locals, async-suffix, bool-prefix, strip-this, raw string,
│   │                                call-site sort, …
│   ├── Csf.Workspace/       ← .sln/.csproj loading (Loading/) + the whole-solution
│   │   └── Loading/             ← parameter/member REORDER pre-pass. The reorder needs the
│   │                                cross-file call graph, so it sits ABOVE the per-file
│   │                                pipeline; ProjectLoader builds one compilation per
│   │                                (project, TFM). FileSetCompilation is the --no-workspace
│   │                                BCL-only fallback.
│   └── Csf.Cli/             ← entry point, file discovery, parallelism, round-trip check, exit codes
├── test/
│   ├── Csf.Domain.Tests/  Csf.Render.Tests/  Csf.Io.Tests/        ← per-component unit tests
│   ├── Csf.Layout.Tests/  Csf.Workspace.Tests/  Csf.Cli.Tests/    ← per-component unit tests
│   ├── Csf.GoldenTests/      ← input.cs + expected.cs snapshot pairs (the spec encoder)
│   └── Csf.CorpusTests/      ← opt-in whole-corpus round-trip + perf gate
├── benchmarks/Csf.Benchmarks/   ← BenchmarkDotNet perf harness
├── docs/
│   ├── formatting-spec.md       ← this document
│   └── todo-author-tagging.md   ← the TODO(@author) rewriter design
└── README.md
```

> **Reconciliation note.** The original design imagined a standalone
> `Csf.Rewriters` project (one sub-folder per concern) and a `Csf.Razor` project.
> Neither shipped that way. The rewrites live inside `Csf.Layout/Rewriters/`
> (split syntactic vs. `Rewriters/Semantic/`) plus the whole-set reorder in
> `Csf.Workspace/`; there is no `Csf.Razor` project (Razor is deferred). The
> `Csf.UnitTests` / `Csf.IntegrationTests` split became per-component
> `Csf.<Component>.Tests` projects instead.

---

## 6. Components & data flow

### Per-file pipeline (`.cs` / `.csx`)

```
[Csf.Io]  read bytes → detect encoding (BOM) → string
   ↓
[Csf.Workspace]  (lazy) get Compilation for owning project.
                 NOTE: whole-solution parameter/member REORDER runs here as a
                 separate pre-pass over the file universe BEFORE the per-file
                 loop below — it needs the cross-file call graph.
   ↓
[Csf.Layout/Rewriters]  per-file rewrites in passes (each a tree walk):

    Mega-pass 1 — semantic rewrites:
      LinqQueryToMethod, SwitchToExpression, VarVsExplicit,
      ThisQualifierStrip, NullChecksToIsPattern, ConcatToInterpolation,
      LongStringToRaw, InvertIfForEarlyReturn, AsyncSuffix, BoolPrefix,
      RenameLocals, FileScopedNamespace, ExpressionBodyNormalize,
      ExplicitAccessModifier, StripRedundantParens, RegionStrip

    Mega-pass 2 — reorder rewrites:
      AlphabetizeCallSites, AlphabetizeNonPublicParams, AlphabetizeUsings,
      ModifierOrderCanonical, MemberReorderKindGrouped, CanonicalTodoMarker

    Mega-pass 3 — trivia rewrites:
      AddTrailingCommas, StripTrailingWhitespace,
      NormalizeBlankLinesBetweenMembers
   ↓
[Csf.Layout]  DocBuilder walks rewritten SyntaxTree → Doc IR
   ↓
[Csf.Render]  DocRenderer renders with width=80 → text
   ↓
[round-trip safety check]  re-parse output; structurally compare to rewritten tree
   ↓
[Csf.Io]  write back with the original encoding (utf-8-bom for .cs/.csx/etc.)
```

### Razor pipeline — **Deferred** (not yet built; design only — see the Razor spec)

```
[Csf.Razor.Parser]  Microsoft.AspNetCore.Razor.Language → Razor AST
   ↓
For each HTML node:        → HtmlDocBuilder → HTML Doc IR fragment
For each C# block (@{…}):  → recurse into .cs pipeline → Doc IR fragment
For each directive (@page, @inject, …): RazorDirectiveBuilder → Doc IR fragment
For each component (<MyC />): HtmlDocBuilder
   ↓
Combine fragments → single Doc IR
   ↓
[Csf.Render]  same renderer (HTML uses 2-space indent context)
   ↓
[Csf.Io]  write back
```

### Doc IR types (in `Csf.Domain`)

```csharp
public abstract record Doc;
public sealed record DocText(string Value)                         : Doc;
public sealed record DocLine(LineMode Mode)                        : Doc;  // Soft, Hard, SoftLine
public sealed record DocGroup(Doc Inner, bool ShouldBreak = false) : Doc;
public sealed record DocIndent(int Levels, Doc Inner)              : Doc;  // +N
public sealed record DocOutdent(int Levels, Doc Inner)             : Doc;  // -N (chained-call dot)
public sealed record DocIfBreak(Doc WhenBroken, Doc WhenFlat)      : Doc;  // e.g. trailing comma
public sealed record DocConcat(IReadOnlyList<Doc> Items)           : Doc;
```

(Hot-path implementation switches to `readonly struct` with discriminated-union encoding for zero heap allocation.)

---

## 7. Performance strategy

### Pass coalescing
25 conceptual rewrites → 3 mega-passes, leveraging that most rewriters touch disjoint node kinds.

### Allocation discipline
- Doc nodes pooled via `ArrayPool<Doc>`; per-thread reusable `DocBuilder`.
- Doc IR encoded as `readonly struct` discriminated unions on hot path.
- `Span<char>` + pooled `StringBuilder` in renderer; no `+`/`Concat` on hot paths.
- `SemanticModel.GetSymbolInfo` results memoized per-pass.

### Parallelism
- File-level: `Parallel.ForEachAsync` capped at `ProcessorCount`.
- Project-level: workspace evaluation parallelized.
- Solution-level: project compilations built concurrently while file enumeration proceeds.
- Pipeline-level: write-back fire-and-forget on a separate task; next file's parse begins immediately.

### Caching
- **Format-skip cache**: shipped 2026-05 as `.csf-cache/` at the git-repo root, **removed 2026-12-16**. In workspace mode every file's key held one hash of the whole workspace (the cross-file rule is on by default), so any edit missed every entry; it could not skip the pre-pass, which is half of a run; the daemon never used it; CI is cold. The daemon's warm workspace is the repeat-run saving. Design history: `archive/2026-05-18-incremental-format-cache-design.md`.
- **Compilation cache** (`~/.cache/csf/compilation/`, cross-run): **Deferred.** What shipped instead is an in-process `MetadataReferenceCache` (`Csf.Workspace/Loading/`) — one decoded `MetadataReference` per DLL path per run; no cross-run on-disk compilation cache yet.

### Daemon mode — **Deferred** (not yet built)
`csf daemon start` would spawn a long-running process listening on a Unix socket / named pipe; editor plugins would format files via JSON-RPC (see § 9), keeping workspace + Compilation hot for a <5 ms per-file round-trip. **No daemon ships today** — `csf` runs invoke-per-process.

### Performance budget (5 000-file solution)

| Operation | Cold | Warm |
|---|---|---|
| Solution startup | <2 s | <100 ms |
| Per-file format (avg) | <10 ms | skipped |
| Whole-solution format | <30 s | <1 s |
| Daemon round-trip per file | n/a | <5 ms |

### NativeAOT readiness
- No reflection-based init (`Activator.CreateInstance`, `Type.GetMethod`).
- No `Expression.Compile`.
- JSON via `[JsonSerializable]` source-generated context.
- Pattern-matched dispatch (compiles to switch tables).
- Pin SDK to .NET 9 LTS.
- Output: `dotnet publish -r linux-x64 -p:PublishAot=true` → ~30 MB native binary per platform.

---

## 8. Error handling

### Failure classes

| Class | Trigger | Handling |
|---|---|---|
| Parse error in input | Roslyn diagnostics with `Error` severity | Skip file; log location; exit 2 |
| Workspace load fail | Project can't restore / resolve | Per-project: fall back to file-only; warn once. `--workspace-strict` fails loud. |
| Unsupported encoding | Not UTF-8 / UTF-8-BOM / UTF-16 | Skip; log; exit 2 |
| Rewriter bug (invalid tree) | Round-trip check fails | Revert to original; log; emit reduced repro to `~/.cache/csf/bugs/`; exit 2 |
| Renderer bug | Output won't re-parse | Same as rewriter bug |
| Concurrent modification | File changed between read and write | Skip; log; exit 2 |
| I/O write error | Disk full, permission | Bubble up; original untouched; exit 3 |
| Spec violation by rewrite | Rewrite touches off-limits symbol | Pre-rewrite analyzer flags off-limits; rewriter checks set; treat violation as bug (revert + log) |

### Round-trip safety check

After all rewrites and rendering:

1. Re-parse the output text → `outputTree`.
2. Compare `outputTree.GetRoot()` with `rewrittenTree.GetRoot()` (structural equality modulo trivia).
3. Equal: write to disk. Not equal: revert; log; exit 2.

The original file is **never** lost.

### Idempotence

`format(format(x)) ≡ format(x)`. Enforced by a CI property test that re-runs the formatter on its own output and asserts no diff.

### Exit codes

```
0  success — no changes needed, or all changes applied
1  --check mode: changes would be made
2  one or more files errored or were skipped
3  catastrophic: workspace load fail, unhandled exception, I/O fail
```

---

## 9. CLI & daemon protocol

### CLI

```
csf [OPTIONS] [PATHS...]

OPERATION:
  --check, -c              Don't write changes; exit 1 if changes would apply.
  --diff                   [DEFERRED — not yet built] Show unified diff per file.
  --jobs, -j <n>           Max parallel files (default: ProcessorCount).

WORKSPACE:
  --workspace <path>       Force a specific .sln or .csproj.
  --no-workspace           File-only mode (semantic rewrites disabled).
  --workspace-strict       Fail loud if workspace can't load.

STDIN:
  --type <cs|csx|cshtml|razor>     Treat stdin as this file type.
  --stdin-filepath <path>          Hint path (for project-aware mode).

OUTPUT:
  --json                   Structured JSON to stdout.
  --quiet, -q              No output unless errors.
  --verbose, -v            Per-file logging.

META:
  --version, -V            Print version and exit.
  --help, -h               Show this help.
```

### Daemon — **Deferred** (not yet implemented)

```
csf daemon start            Listen on ~/.cache/csf/daemon.sock or \\.\pipe\csf-daemon
csf daemon stop
csf daemon status
csf daemon ping
```

Wire protocol — line-delimited JSON-RPC 2.0 (`format`, `check`, `version`, `shutdown`). Requests carry path + content; responses carry formatted text + `changed` flag + any errors.

### Configuration policy

**No config file**, ever. **`.editorconfig` is ignored.** The only respected user knobs are in-source `// @csformat-skip` markers and the operational flags above.

---

## 10. Testing strategy

### Test pyramid

- **Unit tests** (~1 000): per rewriter, per Doc-IR builder method, per renderer method.
- **Integration tests** (~100): whole-pipeline runs, workspace load, daemon round-trip.
- **Golden tests** (~500 → ~3 000): input.* + expected.* snapshot pairs in `test/Csf.GoldenTests/Cases/`. Primary spec encoder.
- **Property tests** (~50): idempotence, round-trip parseability, random C# corpus.
- **Performance benchmarks**: BenchmarkDotNet on hot paths; results posted to PR comments.
- **NativeAOT compile test**: CI builds AOT binary on every PR, all OS targets.

### Corpus seed for round-trip tests

- Snapshot of `<private-repo>` (the user's idiom; Razor + MVC patterns).
- Snapshot of CSharpier's golden corpus (community edge cases).
- Snapshot of the Roslyn source (most diverse C# patterns).
- Snapshot of the .NET runtime source (exotic syntax).

### Test-driven rewrites

Every rewrite ships with a golden test BEFORE its implementation:
1. Add `Cases/N-rewrite-name/input.cs` and `expected.cs` (failing).
2. Implement the rewriter.
3. Test passes; commit.

This is the single most important convention for keeping the formatter trustworthy long-term.

---

## 11. Open questions / TBDs

These came up during design and need answers before implementation lands. None are blockers for starting work, but each will need a decision in the planning phase.

> **Reconciliation (2026-05-23):** several of these were settled by the shipped
> code — where doc and code disagree, **the code is authoritative** (naming:
> `Csf.Layout/Rewriters/Semantic/IdentifierNaming.cs`; ordering: the reorder
> pre-pass in `Csf.Workspace/`). Two are annotated inline below (#3 resolved,
> #9 deferred-with-Razor); the rest are left as the original design record.

1. **CamelCase rule for special types**:
    - `IFoo` → drop leading `I` for variable name? (`IUserService userService` vs `iUserService`). The .NET convention drops it.
    - Generic types in variable names: `List<User> users` (pluralize from element) vs `list` (camelCase of type name)?
    - `Func<…>` / `Action<…>` / `Task<…>`: what's the canonical name? (`func` is uninformative.)
2. **Off-limits attribute alternative**: in addition to `// @csformat-skip` markers, support a `[FormatterIgnore]` attribute? (Probably yes — comments rot, attributes don't.)
3. **`#if` formatting inactive branches**: re-parse-each-combination is correct but expensive. Confirm the perf cost is acceptable or design a cheaper alternative (e.g., parse without preprocessor symbols and treat `#if` blocks as opaque text). **[Resolved.]** The whole-set reorder builds one compilation per (project, TFM) and parses each branch under the symbols that activate it. The per-file layout rewriters parse a single configuration and guard against preprocessor-blindness via `DisabledTextGuard` (not a full re-parse of every combination) — see the residual-9-errors plan's Phase C.
4. **CSharpier compatibility shim**: should `csf` accept CSharpier's `--check` / `--write` flag spellings as aliases for transition?
5. **`global using` autodetection**: when scanning a project, consolidate per-file `global using` directives into a single `GlobalUsings.cs` at project root? Or leave them where they are?
6. **Tuple deconstruction**: confirmed chop_always when ≥ 2 items, but what about declaration form `(int x, int y) result = …` vs assignment form `(x, y) = …`? Both treated the same?
7. **Switch case fall-through alphabetization**: when cases fall through (no `break`), reordering changes behavior. Detect and skip? Currently spec says skip; need exact detection rules.
8. **Public API rewrite policy**: confirmed that Async-suffix and bool-prefix rewrites only apply to non-public members; public members get warnings. Is the warning emitted to stderr? `--json` payload? Both?
9. **Razor `@code` / `@functions` blocks** in `.razor` files: format as type-member-style C# (with the §4.7 member ordering applied). No samples in the corpus — needs validation when first encountered. **[Deferred with Razor — not yet implemented.]**
10. **Extension methods (C# 14 preview `extension` syntax)**: not in language yet; track for future support.

---

## 12. Glossary

- **Doc IR**: the Wadler/Hughes pretty-printer's intermediate representation. A tree of `Text`, `Line`, `Group`, `Indent`, `IfBreak` nodes that the renderer walks with a width budget.
- **Group**: a Doc IR node representing a unit that either fits on one line (flat) or breaks. The renderer makes the flat-vs-broken decision per group.
- **Newspaper rule** (Uncle Bob, *Clean Code*): caller appears above callee. Reading top-down feels like a newspaper — headline first, supporting details after.
- **Outdent**: a Doc IR operation that decreases indent by N levels for its content. Used for chained-call dots that visually sit *outside* the body indent.
- **Chop_always**: wrap policy where every item in a list goes on its own line, regardless of whether the inline form would fit.
- **Mega-pass**: a single tree walk that fires multiple rewriters per node, merging what would otherwise be many sequential `CSharpSyntaxRewriter.Visit` traversals.
- **Round-trip safety check**: post-format step that re-parses the output and asserts structural equality with the rewritten tree, guaranteeing no syntactic damage.
- **Workspace**: Roslyn's term for a loaded `.sln` or `.csproj` with resolved references and a `Compilation` per project. Required for semantic-aware rewrites.
