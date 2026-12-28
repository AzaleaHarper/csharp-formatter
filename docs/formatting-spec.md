# csf formatting spec

`csf` is an opinionated formatter for C# source, Razor views and .NET project files: one layout for every file, no style options. It also makes mechanical rewrites to the code itself (§ 12), each of which a repository can switch off in `.editorconfig`. `csf <path>...` formats files and directories in place; `csf --check <path>...` writes nothing and exits 1 when a file would change. This document says what csf does, rule by rule, each with the code before and after; the code cites a rule as `spec § N`.

Every example is a test: `test/Csf.GoldenTests` (`SpecExamplesTests`) formats each `before` block and asserts the `after` block, so an after block is csf's own output; after a rule change, `CSF_UPDATE_SPEC_EXAMPLES=1 dotnet test test/Csf.GoldenTests` rewrites the after blocks (and fails once, naming what it rewrote). A before fence marked `workspace` is formatted inside a small project, as the rules that need one require, and a word `key=value` on it is a line of that example's `.editorconfig`.

## 1. File-level

- csf writes `.cs`, `.csx`, `.cshtml` and project files as UTF-8 with a byte-order mark. A file that starts with `#!` gets none: the system does not find the line behind one, and `./app.cs` would no longer run.
- csf keeps a file's own line endings: an all-LF file stays LF, an all-CRLF file stays CRLF. A file that mixes the two is left unchanged, with a warning. `end_of_line` in `.editorconfig` decides only for a file with no line break yet.
- csf ends a file with exactly one newline (§ 13 has the one exception, for a view); `insert_final_newline` in `.editorconfig` does not change that. A file with nothing in it but blank lines, or usings it does not need, becomes empty.
- csf strips trailing whitespace from every line, blank lines and the lines of a comment included (in a project file not those of a comment or a value, § 16).
- csf collapses a run of blank lines to one.
- csf keeps every comment and never refuses a file over one. Where a construct has a place of its own for a comment, its section says so. Anywhere else a comment stays between the two tokens it was written between: behind the first when it was written there, above the second when it had a line of its own and csf starts a line with that token. Between two tokens csf writes on one line a `/* */` comment stays inline, and what follows a `//` comment goes on the next line, one level in (a `{` at the indent of the line it belongs to). A directive there keeps a line of its own at column 0.

- csf formats a program of one file (`dotnet run app.cs`) with its `#!` and `#:` lines, which stay as written at the top.

```csharp before id=1-1
namespace Demo;



public class Note
{
    public int Count;


    public int Size;
}
```

```csharp after id=1-1
namespace Demo;

public class Note
{
    public int Count;

    public int Size;
}
```

```csharp before id=1-2
public class Order
{
    public int Size // in crates
    {
        get;
        set;
    }

    public string Label(int books, int free)
    {
        var state = books > free // more taken than free
            ? "full"
            : "open";
        var kind = free switch // by room left
        {
            0 => "none",
            _ => "some",
        };

        return Join(/* first */ state, kind /* last */) /* no blank */ + Size;
    }
}
```

```csharp after id=1-2
public class Order
{
    public int Size // in crates
    { get; set; }

    public string Label(
        int books,
        int free)
    {
        var state
            = books > free // more taken than free
            ? "full"
            : "open";

        var kind
            = free switch // by room left
            {
                0 => "none",
                _ => "some",
            };

        return Join(
            /* first */ state,
            kind /* last */) /* no blank */
            + Size;
    }
}
```

## 2. Indentation and line width

- csf indents with 4 spaces per level, 2 in a view (§ 13), and writes no tabs; `indent_size` and `indent_style` in `.editorconfig` do not change that.
- csf lays code out to fit 80 columns only where § 6 says so: a declaration's name below a type too long for its line, a type too long by itself broken inside its `<...>`, a parameter's attributes above it; where a list hugged to its parentheses would pass 80 columns (below); where a call's lone atom, or lone lambda with an atom body, would pass 80 columns beside its `(` (§ 3, exception 9); where a dictionary entry of two atoms would pass 80 columns on one line (§ 3, exception 10); where an accessor's one-line form would pass 80 columns (§ 3, exception 11); where a single call on an atom would pass 80 columns with its link on the receiver's line (§ 4); where an atom or a pair kept beside an `=` (an initializer, anonymous object or enum member, a parameter default, a `for`, `using (...)` or `fixed (...)` header, a `using var`) would pass 80 columns (§ 3, exception 5); and where a pair would pass 80 columns on its line (§ 3). Every other break is decided by the shape of the code (§ 3) and made at any width.
- csf aligns nothing in columns: a continuation line is indented one level from the line its construct starts on, never under an opening token or an `=`. The one exception is a list hugged to its parentheses, a lambda's parameters, a tuple's items, a positional pattern's subpatterns, a `for` header's clauses and the declarators of a `using (...)` or `fixed (...)` header: the first item stays beside `(` and each later one lines up with it, one column inside the `(` (`(x,` / ` y) => x + y`; `= (1,` / `   2);`), and what breaks inside an item is indented from that column (§ 3, § 10). Where lining up under a `(` far to the right would run a line past 80 columns, and the list fits with `(` ending its line and its items one level in, it takes that form instead (`Use(` / `    handler: (` / `        first,` / `        second) => ...`); so it does where the hugged form fits only by breaking an atom inside it, whose atoms that form keeps whole (`IMethodSymbol m => (` / `    (m.ReducedFrom ?? m).TypeParameters,` / `    m.TypeArguments),`): atoms break last, so it keeps hugging only where the list moved in would break one too, or run past 80 columns where the hugged form does not. A `//` comment counts for nothing, as in every width test.

```csharp before id=2-1
public class Grid
{
	private int   _rows  = 1;
	private int   _width = 2;

	public int Area()
	{
		return _rows * _width;
	}
}
```

```csharp after id=2-1
public class Grid
{
    private int _rows
        = 1;

    private int _width
        = 2;

    public int Area()
    {
        return _rows * _width;
    }
}
```

An `.editorconfig` that sets `indent_size = 2` and `indent_style = tab` gets the same four spaces:

```csharp before id=2-2 indent_size=2 indent_style=tab
public class Lamp
{
  public bool IsOn;
}
```

```csharp after id=2-2
public class Lamp
{
    public bool IsOn;
}
```

## 3. Wrap policy

csf lays code out by what a construct is, never by where it stands: the same expression takes the same shape as a statement, after `=`, after `return`, `throw` or `yield return`, as an operand, as an argument, inside the parentheses of an `if`, `while`, `do`, `switch`, `for`, `foreach`, `using`, `lock`, `fixed` or `catch ... when` header, as an expression body, as a lambda body, as a switch-expression arm's result, after `when`, in a `case` label and as an element of an initializer or collection expression.

**Atoms.** An atom has no splittable parts and is written whole on one line, however long: a literal (an interpolated string included, holes and all); an identifier; `this`, `base`, `default`, `typeof(...)`, `sizeof(...)`, `nameof(...)`; a type name; a single link on a name, `this`, `base`, `field`, a type or an argument-free call on a bare name, the link a member (`o.Id`, `p.IsActive`, `this.Count`, `o?.Ok`, `Locale.EnGb`, `string.Empty`) or a call with an empty argument list (`o.Reset()`, `_items.Clear()`, `base.Sound()`, `o?.Reset()`, `Guid.NewGuid()`, `Open()`, `Make().Id`), the semantic model deciding what is a type and a capitalised name it cannot resolve counting as one, where two links (`this.Items.Clear()`, `Guid.NewGuid().ToString()`) or an argument (`o.Reset(1)`) make a chain (§ 4); an element access with its receiver (`_arr[0]`, `o.Items[i]`, `s[1..^1]`), a list with an index that is not an atom chopping as an argument list does (exception 3); a range of atoms (`1..^1`, `2..`, `..`); an empty list (`()`, `[]`, `new()`); a declaration expression with one designation (`out var x`); a pattern with no sub-pattern (`null`, `not null`, `> 0`, `int n`, `var x`, `_`); an attribute whose one argument is an atom (`[Collection("x")]`, `[InlineData(1)]`); and a prefix or postfix operator, a cast, `await`, `ref`, `checked(...)` or a type test (`is T`, `is T t`, `as T`) applied to an atom. A single link stays on its receiver's line while that line, what follows included, fits in 80 columns; past it the link takes a line of its own one level in, as a chain's links do (`= Defaults` / `    .Scheme;`, `return order` / `    .Quantity;`, `services` / `    .AddScoped<IStore, Store>();`), a type's member and a generic call included; a link's `<...>` never breaks, and a dotted name that resolves to a type or a namespace (`System.Console`) is one name and never splits, the member after it moving alone (`Outer.Settings` / `    .Scheme`). As the value of an initializer member, an anonymous object member, an enum member or a parameter default an atom stays beside its `=` (`Id = 1`, `Stamp = Guid.NewGuid()`, `Flags = 0`) while that line, what follows the value included, fits in 80 columns; past it, and for any other value, the value splits after the `=` as a declaration's does (`Reference` / `    = Defaults.Reference,`). A comment after the `=` or inside the value, and a token spanning lines, keep the atom beside the `=` at any width.

**Pairs.** Two atoms joined by one binary operator, whichever operator, are a pair (`i < n`, `a + b`, `count == 1`, `x & Mask`, `a && b`, `name ?? "none"`, `int or long`) and are written whole on one line wherever they stand while that line, what follows the pair included, fits in 80 columns: `if (i < n)`, `return a + b;`, `var ok` / `    = count == 1;`, `p => p.Age >= 18`, `case 2 or 3:`. Past 80 columns a pair breaks before its operator as a chain with parts does where it stands (`return first` / `    ?? second;`; `return value is int` / `    or long;`); a pair holding a comment or a token spanning lines, and one with an operand that opens a block, stay whole at any width. A pair is not an atom: as an operand of an enclosing operator it has parts, so `a + b > 0` breaks at `>`, `a + b * c` breaks at `+` with `b * c` whole, and `a && b > 0` breaks at `&&`. A parenthesised expression has parts too: `(0.5 * mass) * (velocity * velocity)` breaks at the outer `*` with each product whole. An operand that opens a block, nothing of it breaking before the block (an object creation with an initializer and no arguments, a collection expression, an anonymous object, an array creation with an initializer, a `with` on an atom, a switch expression), counts as an atom for the pair rule: the pair's line holds its header and the block opens below at that line's indent (`if (o == new Order` / `    {` / `        Id = 1,` / `    })`; `x` / `    = a + new Order` / `    {` / `        Id = 1,` / `    };`), where `o == new Order(1, 2) { Id = 1 }` breaks at `==` as any chain with an operand that has parts does. As the value of an initializer member, an enum member or a parameter default a pair splits after the `=` as any value with parts does.

**The rule.** A construct with two or more parts breaks the same way wherever it stands. The first part stays on the line the construct starts on; every later part starts a line of its own, one level in from the construct's first line. A statement's continuation lines share one level: the `=` line, the operator lines of the value's chain and the `?`/`:` lines of a ternary all sit one level in from the line the statement starts on (`var d` / `    = Weigh(` / `        2,` / `        1)` / `    ?? 1;`); a first part's own continuation (arguments, links, an opened block) is one level in from the line it starts on; a later part that is itself a construct puts its own continuation one level past the operator line it follows, so each level of nesting is one level of indent (`    + mass` / `        * gravity`; `    + Make(` / `        3,` / `        4)`). A member's expression-body `=>` line is the statement's continuation line (`=> ok` / `    ? "yes"` / `    : "no";`); a lambda's body continues one level in from the lambda's own line (`= o => o.Check(` / `        1,` / `        2)` / `        + 1;`). Where there is no statement continuation line (an argument, an arm's result, an initializer element) the operator and `?`/`:` lines sit one level past the line the value starts on (`Use(` / `    a` / `        && b` / `        && c);`). Inside a statement header's parentheses the construct starts on the keyword's line and its continuation lines are one level in from the keyword's line, so the body's braces below stand apart from them (`foreach (var size in sizes.Where(` / `    s => s > 0))`); a construct that opens a block on the keyword's line puts the block one level in too and its operator lines at that same level (`if (o is Order` / `    {` / `        Id: 1,` / `    } order` / `    && order.Ok)`).

The constructs and their shapes:

- **An argument list** (a call, an object creation, `base(...)`, `this(...)`, an attribute with two or more arguments, a collection expression's `with(...)`) with one or more arguments: `(` ends the line, one argument per line one level in, `)` hugging the last. An empty `()` stays inline. A call whose only argument is an atom, or a lambda with an atom body, keeps it beside `(` while the line fits (exception 9); any other lone argument chops (`Use(` / `    a + b)`, `.Where(` / `    p => p.Age >= 18)`).
- **A parameter list** (a method, constructor, delegate, local function, indexer, lambda or anonymous method) with one or more parameters, a lambda's with two or more: as an argument list, whatever the width, but a lambda's hugs its parentheses, the first parameter beside `(` and each later one on a line of its own lined up with it, unless that would pass 80 columns (§ 2), and `) =>` ends its last line with the body after it (§ 10). An empty `()` stays inline, and a lambda's single parameter, typed or not, is one part and stays on the line (`x =>`, `(int x) =>`; § 10).
- **A member-access chain** of two or more links (§ 4): the receiver stays on its line; every `.` or `?.` link whose receiver is a value starts a line of its own one level in, its argument list breaking from that line, an index staying glued to its link; a link whose receiver is a type or a namespace stays on its receiver's line (`Factory.Create(` ends the line; `Console.WriteLine(`; `Guid.NewGuid()` / `    .ToString()`). A single call on an atom keeps its link on the receiver's line while that line fits in 80 columns, as a call on a type does (`_items.Add(x)`, `this.Save(` ends the line, `_handler?.Invoke(`); a single call on a receiver with parts, or on a call or an object creation, starts a line of its own (`Make(1)` / `    .Add(x)`, `Make()` / `    .Add(x)`). A single member link on a receiver with parts starts a line of its own only when the receiver breaks (`Make(` / `    1,` / `    2)` / `    .Id`; `(a + b).Id` stays), an index staying glued to its receiver whatever happens (`Make(` / `    1,` / `    2)[0]`). The target of an assignment is laid out as any other value: `o.Id` / `    = v;` and `o` / `    .Owner` / `    .Id` / `    = v;`.
- **A binary chain**, whichever the operator: three or more operands of one operator, two operands of which one has parts (a pair, a parenthesised expression, a call, a chain, a collection expression), or a pair past 80 columns. The first operand stays and every later operand starts a line with its operator first, at the statement's continuation level (`var potential` / `    = mass` / `    * gravity` / `    * height;`; `return Weigh(` / `    2,` / `    1)` / `    + 1;`; `var y` / `    = name` / `    ?? Fallback(` / `        1,` / `        2);`). Every operand that is an atom or a pair is written whole on its line (`var m` / `    = a` / `    + b * c;`); a later operand that is a chain of another operator breaks one level past its operator line (`    + mass` / `        * gravity` / `        * height`); a chain of chains as a first operand flattens to the one level (`return mass` / `    * gravity` / `    * height` / `    > 1` / `    && velocity > 2;`). A type test (`is T`, `as T`) is a postfix on its operand: the operand breaks as it would anywhere and ` as T` follows on its last line (`var g` / `    = Weigh(` / `        2,` / `        1) as object;`). A chain holding a comment its one-line form cannot carry breaks however short (§ 9).
- **A ternary** breaks in every position, however short: the condition stays on the line, its own operator lines at the statement's continuation level; `? whenTrue` and `: whenFalse` each start a line at that same level (`var label` / `    = ok` / `    ? "yes"` / `    : "no";`; `=> _maybe is null` / `    || _count == 0` / `    ? "a"` / `    : "b";`). A branch with parts puts its continuation one level past its `?` or `:` line, a nested ternary included (`    : n < 10` / `        ? "small"` / `        : "large";`). Where there is no statement continuation line (an argument, an arm's result, an element) the `?`/`:` lines sit one level past the line the ternary starts on (`Use(` / `    ok` / `        ? 1` / `        : 2);`). Only a ternary inside an atom (an interpolation hole) goes with that line; as an operand it has parts, so `a + (ok ? 1 : 2)` breaks at `+` and the ternary breaks after it (`    + (ok` / `        ? 1` / `        : 2)`).
- **A tuple literal or a deconstruction** with two or more items: hugged to its parentheses, the first item beside `(`, each later one on a line of its own lined up with it one column inside `(`, `)` hugging the last (`= (1,` / `   2);`; `var (x,` / `     y)`; § 2), unless lining up would pass 80 columns (§ 2). A comment after `(` or above the first item, after the last item or before `)` has no place beside a parenthesis an item shares: such a tuple chops as an argument list does, `(` ending the line, one item per line one level in. A `foreach` header's deconstruction stays inline (exception 4).
- **An object, collection or array initializer `{ }`, an anonymous object and a `with { }`** with one or more elements: `{` on a line of its own at the indent of the line that opens it, one element per line one level in, `}` on a line of its own, a trailing comma after every element, the last included (§ 12). A `Name = value` element whose value is an atom stays on one line (`Id = 1,`, `Owner = owner.Name,`); any other value splits at `=` as a declaration does (`Name` / `    = Make(` / `        x,` / `        y),`), a collection value included (`Tags` / `    =` / `    [` / `        1,` / `    ],`). An element that is itself an initializer (the `{ key, value }` of a dictionary, a row of a multi-dimensional array) opens `{` on its own element line, its items one level in, `}` closing on a line of its own, with no blank line around it and no trailing comma inside (the grammar forbids one there, CS1525); a dictionary entry of two atoms stays on one line while it fits (exception 10). Below C# 12 an array initializer value (`int[] primes = { 2, 3 }`) puts `=` on the continuation line alone and `{` on the line after it at the same column; from C# 12 it is a collection expression (§ 12) and takes the same shape. **A collection expression `[ ]`** with one or more elements is laid out as an Allman brace block: after `=`, a member's `=>` or an arm's `=>` the operator takes its continuation line alone and `[` opens on the line below it at the same column (`int[] primes` / `    =` / `    [` / `        2,` / `        3,` / `    ];`; `Tags` / `    =` / `    [` as an initializer or anonymous member's value; `1` / `    =>` / `    [` as an arm's result); after `return`, `throw`, `yield return`, a lambda's `=>`, an `is` or a pair's operator the keyword or operator ends its line and `[` opens on the next line one level in from the statement (`return` / `    [` / `        1,` / `    ];`; `= () =>` / `        [`; `if (o is` / `    [` / `        1,` / `    ])`; `var same` / `    = o.Tags ==` / `    [`); where the collection starts a line of its own (an argument, an element) `[` starts that line (`Send(` / `    [` / `        1,` / `    ]);`). One element per line one level in from `[`, `]` on a line of its own at the `[` column, a trailing comma after every element; an empty `[]` stays on its line.
- **A pattern**: a property pattern `{ }` breaks as an initializer does (a trailing comma after every subpattern), a list pattern as a collection expression (after `is` `[` opens on the line below, one level in from the statement; in an arm or a `case` label `[` ends the line it starts on; one pattern per line one level in, `]` below at the `[` column, a trailing comma after the last), a positional pattern of two or more items hugged as a tuple is (the first subpattern beside `Type(` or `(`, each later one lined up with it one column inside `(`, `)` hugging the last: `if (o is (1,` / `          2))`; past 80 columns as § 2 says; a property pattern that follows opens `{` on the next line at the pattern's indent), an `and`/`or` chain as a `&&` chain (two atom patterns are a pair, `int or long`, `> 0 and < 10`; three break), its combinator lines at the position's level wherever the tested expression's own lines end (`var kind` / `    = node.Kind is 1 or 2` / `    or 3;`); a designation (`} order`), a `when` clause and `=>` or `:` follow on the pattern's last line. The same after `is`, in a switch-expression arm and, with the item level and the `when` rule of the next bullet, in a `case` label.
- **A switch expression**: one arm per line, a trailing comma after every arm; the result follows `=> ` on the arm's line and lays out as a `return` value does, after a pattern broken over lines from the pattern's last line (`(3,` / ` 4) => Make(` / `     5,` / `     6),`). A `when` clause whose condition is an atom or a pair (`when ready`, `when i > 0`, `when a && b`) stays on the pattern's line when the pattern is one line, while that line fits in 80 columns, the result counted up to its first line break (`Order o when o.Ok => Make(`); any other condition, one whose line would pass 80 columns, and any `when` after a pattern broken over lines, starts the next line one level in from the pattern's first line, its condition breaking from there, and `=>` then starts a line of its own at that indent (`Point(5,` / `      6) r` / `    when r.Ok` / `    => "ready",`). The sections of a switch statement each take braces (§ 5). A `case` label's pattern breaks the same way, a positional pattern's subpatterns hugging `case (` and a list pattern's items one level in from `case` (`case (1,` / `      2):`; `case [` / `    1,` / `]:`), a property pattern's `{` at that level and its items one more in, so the braces stand apart from the section's (`case Order` / `    {` / `        Id: 1,` / `    }:`); its `when` clause stays on the pattern's line when the pattern is one line and the condition is an atom or a pair, while that line fits in 80 columns, and otherwise takes a line of its own one level in from `case`, the designation staying on the pattern's last line (`case Point(1,` / `           2) q` / `    when q.Ok:`); `:` hugs the last line.
- **A lambda**: its header stays on its line, ` => ` follows it and the body starts on that same line (exception 1) and lays out as a `return` value does: `p => p.Age >= 18` is a pair and stays, `p => Make(` / `    p,` / `    1)` chops, `p => a` / `    && b` / `    && c` breaks. A block body opens `{` on the next line at the indent of the line the lambda starts on, as any Allman block does (§ 5, § 10): `x =>` / `{` / `    Use(x);` / `}`.
- **An assignment or initialized declaration**: the `=` (or `+=`, `??=`, ...) starts a continuation line one level in, whatever the value, and the value starts on that line. Inside a `for`, `using (...)` or `fixed (...)` header, and in a `using var` statement, a declaration whose value is written whole (an atom or a pair) keeps it beside `=` while the line fits in 80 columns (exception 5); past it, and for any other value, the value splits at `=` the same way (`using (var r` / `    = Open(` / `        s,` / `        1))`). A `using (...)` or `fixed (...)` header of several declarators hugs the parenthesis as a `for` header's clauses do, the first declarator beside it and each later one on a line of its own lined up with it, `)` hugging the last (`using (var a = Open(),` / `       b = Open())`); past 80 columns, where it fits, and after a comment on the `(`, the parenthesis ends its line and the declarators go one level in.
- **A `for` header** with any clause: the clauses hug `for (` as a tuple's items do, the first beside it and each later one on a line of its own lined up with it one column inside `(`, `)` hugging the last (`for (var i = 0;` / `     i < n;` / `     i++)`); where that would pass 80 columns and the form with `for (` ending its line fits, and after a comment on the `(`, the clauses go one level in below `for (` instead (`for (` / `    var i = 0;` / `    i < n;` / `    i++)`). A clause of several declarators, initializers or incrementors puts the first on the clause's line and every later one on a line of its own at that same column (`for (int i = 0,` / `     j = n;`); an empty clause is a bare `;` line, and `)` hugs the last clause whichever that is (`for (;` / `     i < n;)`); a comment after a `;` stays after it; `for (;;)` stays inline.
- **A query expression** csf keeps (§ 12 rewrites the simple ones into method calls): `from` stays on the line the query starts on and every later clause starts a line of its own one level in, its value breaking from there as it would anywhere (`return from o in orders` / `    join l in lines on o.Id equals l.OrderId` / `    where o.Ok` / `    select new` / `    {` / `        o,` / `        l,` / `    };`); an `orderby` with several keys puts the first on the clause's line and every later one on a line of its own one level in; an `into` continuation keeps `into g` on the line of the `group` or `select` that carries it and its own clauses carry on at the level of the clauses before it (`    group o by o.Kind into g` / `    select g.Count();`). A comment after a clause stays on that clause's line and a comment on a line of its own between clauses keeps its line at the clauses' level; only a comment inside a clause but outside its values (`join l in lines /* c */ on`) keeps the query's text (exception 7).
- **A base list** (`: A, B`), the first base on the line after the type name, and each `where` constraint on a line of its own (§ 6).
- **A member's expression body**: `=>` starts a line one level in (§ 6) and the body starts on that line and lays out as a `return` value does; an accessor's atom or pair body stays on the keyword's line while it fits (exception 11).
- **A type name** is an atom and stays whole; only § 6's width rule breaks a type too long for its line, inside its `<...>` or tuple `(...)` of two or more items, one item per line. An interpolated string's holes never break (a hole stays on one line, however long).

**Exceptions.** These, and only these, are written in a shape of their own:

1. A lambda keeps `=>` and the start of its body on its parameter line; the body itself breaks as the same code would anywhere.
2. An attribute whose one argument is an atom stays inline while its line fits in 80 columns, `[Collection("x")]`, `[InlineData(1)]`, past it taking a line of its own one level in as any other argument does (`[Description(` / `    Messages.NotFound)]`); a call's one atom stays beside `(` while the line fits (exception 9), and an attribute whose one argument has parts chops (`[Attr(` / `    new[]` / `    {` / `        1,` / `        2,` / `    })]`).
3. An element access is one unit with its receiver, the brackets glued to it: `_arr[0]`, `o.Items[i]`, `m[i, j]`, `s[1..^1]`, while its line fits in 80 columns, past which the link the brackets belong to takes a line of its own first, the brackets with it (`return _store` / `    .Quantities[index];`); a list with an index that is not an atom, and one whose line still passes 80 columns, chops as an argument list does, `[` ending the line, one index per line one level in, `]` hugging the last (`_arr[` / `    Compute(1)];`; `return _arr[` / `    o` / `        .Items` / `        .Count];`). A lone tuple key opens on the bracket's line and hugs it as any tuple does, `)]` hugging the last item (`limits[(nameof(Tokens.Limits),` / `        Purpose.Invitation)]`). An initializer's index entry follows the same rule, and once its key breaks its `=` takes the next line as a statement's does (`[(` / `    nameof(Tokens.Limits),` / `    Purpose.Invitation)]` / `    = 1,`).
4. A `foreach` header's deconstruction stays inline: `foreach (var (a, b) in pairs)`; the source after `in` lays out as any value.
5. A `for`, `using (...)` or `fixed (...)` header's declaration, and a `using var` statement, keep a value written whole (an atom or a pair) beside its `=` while the line fits in 80 columns: `var i = 0`, `var i = list.Count`, `var i = n - 1`, `using (var r = Open())`, `using var s = Stream;`. Past 80 columns, and for any other value, the value splits at `=` as a declaration's does (`for (var i` / `         = Compute(n);`; `using var stream` / `    = OpenTheStream();`), the clauses staying hugged; but where a header's value written whole would pass 80 columns, and with `(` ending the line the clauses fit, they move one level in and the value stays beside `=` (`for (` / `    var i = list.Count;`; § 2: atoms break last). A `using var` whose type and name are too long together puts the name below the type (§ 6), and there the value stays beside the name while that line fits (`using Runner<Context>` / `    runner = Create();`).
6. A `using` directive and a namespace name never wrap (§ 6).
7. A construct holding a comment or a directive that its broken form has no place for keeps the text it had, or breaks as it does without the comment, which then stays between its two tokens (§ 1).
8. An interpolation hole that the language version keeps on one line (below C# 11) keeps every list inside it inline (CS8967).
9. An argument list (a call, an object creation, `base(...)`, `this(...)`, a base type's arguments, a collection expression's `with(...)`) whose only argument is an atom (`index`, `nameof(order)`, `initialState: false`, `ref value`, `out var parsed`) or an expression-bodied lambda with at most one parameter and an atom body (`x => x.Name`, `_ => Default`, `() => value`, `(int x) => x.Id`, `async o => await o.RunAsync()`) keeps it beside `(` while that line, what follows `)` included, fits in 80 columns: `Directory.CreateDirectory(_root)`, `throw new ArgumentNullException(nameof(order))`, `.Select(x => x.Name)`, `new Lazy<Clock>(() => Clock.Default)`. Past 80 it chops as any argument does, the atom on its own line, where it breaks as § 3 says only if that line too passes 80 columns (`.AddSingleton<IFoo>(` / `    sp => sp.GetRequiredService<Foo>())`). A pair or any argument with parts (`Use(` / `    Make(1))`), a second argument, a comment in the list, a token spanning lines (a verbatim or raw string), and a lambda with attributes, an explicit return type or a parameter default all chop as before.
10. A dictionary entry `{ key, value }` whose two items are both atoms stays on its element line, `{ "Accept", accept },`, while that line fits in 80 columns; past 80, with an item that has parts, with a comment or a directive inside its braces, or with a token spanning lines, it takes the block form as any element initializer does. An entry of three or more items and a row of a multi-dimensional array keep the block form.
11. A `get`, `set`, `init`, `add` or `remove` accessor whose expression body is an atom, a pair, or an assignment of an atom to an atom stays on one line, `get => _name;`, `set => _name = value;`, `add => _changed += value;`, while that line fits in 80 columns, as an auto-accessor does. Past 80, with a body that has parts (`private set` / `    => SetField(` / `        ref _ready,` / `        value);`), with a comment or a directive between the keyword and the `;`, or with a token spanning lines, `=>` starts its own line as before. A property's or an indexer's own expression body is not an accessor and keeps `=>` on a line of its own (`public string Name` / `    => _name;`).

A type or a name too long for its line breaks as § 6 says. csf aligns nothing: every continuation indent is a whole number of levels (§ 2).

```csharp before id=3-1
public class Printer
{
    public void Print(string text, int copies)
    {
        Send(text, copies, Options.Duplex);
        Send(text, copies, settings.Printer.Name);
        Reset();
    }
}
```

```csharp after id=3-1
public class Printer
{
    public void Print(
        string text,
        int copies)
    {
        Send(
            text,
            copies,
            Options.Duplex);

        Send(
            text,
            copies,
            settings
                .Printer
                .Name);

        Reset();
    }
}
```

```csharp before id=3-2
[Collection("Printers")]
[Route("api/printers", Name = "Printers")]
public class PrinterController
{
}
```

```csharp after id=3-2
[Collection("Printers")]
[Route(
    "api/printers",
    Name = "Printers")]
public class PrinterController { }
```

```csharp before id=3-3
public class Builder
{
    public Order Build()
    {
        var order = new Order { Id = 1, Tags = ["new", "paid"] };
        int[] sizes = [1, 2, 3];
        var pair = (first: 1, second: 2);
        var (first, second) = pair;
        return order;
    }
}
```

```csharp after id=3-3
public class Builder
{
    public Order Build()
    {
        Order order
            = new()
            {
                Id = 1,
                Tags
                    =
                    [
                        "new",
                        "paid",
                    ],
            };

        int[] sizes
            =
            [
                1,
                2,
                3,
            ];

        var pair
            = (first: 1,
               second: 2);

        var (first,
             second)
            = pair;

        return order;
    }
}
```

```csharp before id=3-4
public class Gate
{
    public bool Open(Visitor visitor)
    {
        if (visitor.HasTicket && visitor.Age >= 18)
        {
            return true;
        }

        return visitor.IsStaff || visitor.IsGuest;
    }

    public bool Any(List<Visitor> visitors)
    {
        return visitors.Any(v => v.HasTicket && v.IsStaff);
    }
}
```

```csharp after id=3-4
public class Gate
{
    public bool Any(
        List<Visitor> visitors)
    {
        return visitors.Any(
            v => v.HasTicket && v.IsStaff);
    }

    public bool Open(
        Visitor visitor)
    {
        if (visitor.HasTicket
            && visitor.Age >= 18)
        {
            return true;
        }

        return visitor.IsStaff || visitor.IsGuest;
    }
}
```

```csharp before id=3-5
using System.Collections.Generic;

public class Loader
{
    public void Load()
    {
        var path = Resource;
        int[] sizes = [1, 2];
        for (var i = 0; i < sizes.Length; i++)
        {
            total += sizes[i];
        }
    }
}
```

```csharp after id=3-5
using System.Collections.Generic;

public class Loader
{
    public void Load()
    {
        var path
            = Resource;

        int[] sizes
            =
            [
                1,
                2,
            ];

        for (var i = 0;
             i < sizes.Length;
             i++)
        {
            total
                += sizes[i];
        }
    }
}
```

```csharp before id=3-6
public class Ids
{
    public void Make()
    {
        var created = Factory.Create(1, 2);
        var id = Guid.NewGuid();
        var locale = Locale.EnGb;
    }
}
```

```csharp after id=3-6
public class Ids
{
    public void Make()
    {
        var created
            = Factory.Create(
                1,
                2);

        var id
            = Guid.NewGuid();

        var locale
            = Locale.EnGb;
    }
}
```

```csharp before id=3-7
public class Rating
{
    public string Name(int stars)
    {
        return stars switch { 1 => "poor", 2 => "fair", _ => "unknown" };
    }

    public void Report(int stars)
    {
        switch (stars)
        {
            case 1:
                Log("poor");
                break;
            default:
                Log("unknown");
                break;
        }
    }
}
```

```csharp after id=3-7
public class Rating
{
    public string Name(
        int stars)
    {
        return stars switch
        {
            1 => "poor",
            2 => "fair",
            _ => "unknown",
        };
    }

    public void Report(
        int stars)
    {
        switch (stars)
        {
            case 1:
            {
                Log("poor");

                break;
            }
            default:
            {
                Log("unknown");

                break;
            }
        }
    }
}
```

```csharp before id=3-8
public class Repository<TKey, TValue> : Store, IRepository<TKey, TValue> where TKey : notnull where TValue : class
{
    private Dictionary<TKey, TValue> _items;
    private Dictionary<TKey, IReadOnlyList<KeyValuePair<TValue, TValue>>> _pairsByKey = new();
}
```

```csharp after id=3-8
public class Repository<TKey, TValue>
    : Store,
    IRepository<TKey, TValue>
    where TKey : notnull
    where TValue : class
{
    private Dictionary<TKey, TValue> _items;

    private Dictionary<TKey, IReadOnlyList<KeyValuePair<TValue, TValue>>>
        _pairsByKey
            = new();
}
```

```csharp before id=3-9
public class Labels
{
    public string Plural(int count)
    {
        return count == 1 ? "1 item" : $"{count} items";
    }
}
```

```csharp after id=3-9
public class Labels
{
    public string Plural(
        int count)
    {
        return count == 1
            ? "1 item"
            : $"{count} items";
    }
}
```

```csharp before id=3-10
public class Positions
{
    private readonly int _field = Make(1, 2);

    public int Body => Make(1, 2);

    public Func<int, int> Lambda = x => Make(x, 2);

    public IEnumerable<int> Every(int a, object o)
    {
        Make(1, 2);
        var value = Make(1, 2);
        var sum = Make(1, 2) + a;
        Use(Make(1, 2));
        if (Make(1, 2))
        {
        }
        foreach (var item in Make(1, 2))
        {
        }
        lock (Make(1, 2))
        {
        }
        var label = o switch
        {
            1 => Make(1, 2),
            int i when Make(i, 2) => "when",
            _ => "other",
        };
        switch (o)
        {
            case int i when Make(i, 2):
            {
                break;
            }
        }
        yield return Make(1, 2);
        throw Make(1, 2);
    }
}
```

```csharp after id=3-10
public class Positions
{
    private readonly int _field
        = Make(
            1,
            2);

    public Func<int, int> Lambda
        = x => Make(
            x,
            2);

    public int Body
        => Make(
            1,
            2);

    public IEnumerable<int> Every(
        int a,
        object o)
    {
        Make(
            1,
            2);

        var value
            = Make(
                1,
                2);

        var sum
            = Make(
                1,
                2)
            + a;

        Use(
            Make(
                1,
                2));

        if (Make(
            1,
            2))
        {
        }

        foreach (var item in Make(
            1,
            2))
        {
        }

        lock (Make(
            1,
            2))
        {
        }

        var label
            = o switch
            {
                1 => Make(
                    1,
                    2),
                int i
                    when Make(
                        i,
                        2)
                    => "when",
                _ => "other",
            };

        switch (o)
        {
            case int i
                when Make(
                    i,
                    2):
            {
                break;
            }
        }

        yield return Make(
            1,
            2);

        throw Make(
            1,
            2);
    }
}
```

```csharp before id=3-11
public class Levels
{
    public double Energy(double kinetic, double potential, double mass, double gravity, double height, int n)
    {
        var d = Weigh(2, 1) ?? 1;
        var size = n == 0 ? "none" : n < 10 ? "small" : "large";
        return kinetic + potential + mass * gravity * height + Make(3, 4);
    }
}
```

```csharp after id=3-11
public class Levels
{
    public double Energy(
        double kinetic,
        double potential,
        double mass,
        double gravity,
        double height,
        int n)
    {
        var d
            = Weigh(
                2,
                1)
            ?? 1;

        var size
            = n == 0
            ? "none"
            : n < 10
                ? "small"
                : "large";

        return kinetic
            + potential
            + mass
                * gravity
                * height
            + Make(
                3,
                4);
    }
}
```

## 4. Chained calls

- csf breaks a chain of two or more `.` or `?.` links one link per line, each link indented one level from the receiver's line; the first receiver stays on the line that starts the statement. A single link on a name, `this`, `base` or a type, a member (`_items.Count`, `order.Name`, `o?.Ok`) or a call with an empty argument list (`_items.Clear()`, `o.Reset()`, `base.Sound()`, `o?.Reset()`), is an atom and stays whole wherever it stands while its line fits in 80 columns, its link taking a line of its own past it (§ 3), as does an element access with its receiver (`o.Items[i]`); an index stays glued to its link (`o` / `    .Items[i]` / `    .Id`). A single member link on a receiver with parts starts a line of its own only when the receiver breaks (`Make(` / `    1,` / `    2)` / `    .Id`); on a one-line receiver it stays (`(a + b).Id`). A single call on an atom or a type keeps its link on the receiver's line whatever its arguments: `_items.Add(x)`, `_items.AddRange(` / `    first,` / `    second)`, `_handler?.Invoke(args)`; its argument list breaks from that line. Where `receiver.Name(` would pass 80 columns, the link takes its own line (`await _authenticationRepository` / `    .SaveTrustedDeviceRegistrationForTheUserAsync(` / `        order,` / `        token);`); a call with no arguments moves only when its line, with what follows, passes 80 columns and the link's own line would fit. A `?.` link after such a call goes with it: on the call's line while the call joins, on a line of its own below a call that broke (`typeof(Order)` / `    .GetCustomAttribute<Mark>()` / `    ?.Value`). A call on a type moves the same way (`= CookieHelper` / `    .CreateCollection(` / `        request,` / `        options);`). A single call on a receiver with parts, or on a call or an object creation, starts a line of its own (`Make(1)` / `    .Add(x)`, `Make()` / `    .Add(x)`, `new StringBuilder()` / `    .ToString()`), since the two calls are a chain.
- A link whose receiver is a type or a namespace stays on its receiver's line (`Console.WriteLine(`, `Guid.NewGuid()`, `new Text.StringBuilder()`), so a chain of two or more links breaks from its first value receiver on (`Guid.NewGuid()` / `    .ToString()`). It stays as a single link on a type does (§ 3): a call with arguments while `Type.Name(` fits in 80 columns, any other link while its line fits; past it the link takes a line of its own as the links after it do (`= Substitute` / `    .For<IOrderStore>()` / `    .Received()`). The semantic model decides what a receiver is, which matters only in such a chain and for a dotted name: a single link lays out the same on a type and on a value, and a name that resolves to a type or a namespace is one name. A name it cannot resolve (a type of the project's own, or one its implicit usings import, in a file formatted without its project) is read by its casing: a capitalised name is a type, and so is a dotted name of capitalised parts (`Environment.SpecialFolder.UserProfile`), except that before a call its last part is a type's member, since casing cannot tell `System.Console` from `Console.Out` and the latter is the shape code with `using` directives has. So `Console.Out.WriteLine()` and `System.Console.Out.WriteLine()` break before `.WriteLine` with or without a model, where a namespace-qualified call, `System.Console.WriteLine()`, breaks there only without one. A receiver of `?.` is a value whatever its name: `?.` cannot apply to a type.
- csf treats a null-conditional assignment (`a?.b.c = x`) as a chain: the links break and the `=` takes its continuation line.
- A chain inside a broken list, a condition, an arm or a body breaks the same way, one level in from the line it starts on (§ 3).

```csharp before id=4-1
public class Query
{
    public List<string> Names(List<Person> people)
    {
        return people.Where(p => p.IsActive).Select(p => p.Name).ToList();
    }

    public void Clear(Cache? cache)
    {
        cache?.Items.Clear();
        _items.Clear();
        _items.Add(1);
        Console.WriteLine();
    }
}
```

```csharp after id=4-1
public class Query
{
    public void Clear(
        Cache? cache)
    {
        cache
            ?.Items
            .Clear();

        _items.Clear();

        _items.Add(1);

        Console.WriteLine();
    }

    public List<string> Names(
        List<Person> people)
    {
        return people
            .Where(p => p.IsActive)
            .Select(p => p.Name)
            .ToList();
    }
}
```

```csharp before id=4-2
public class Chains
{
    public void Run(Order o, Owner v)
    {
        var id = Guid.NewGuid().ToString();
        var text = new Text.StringBuilder().Append(id).ToString();
        o.Id = v.Id;
        o.Owner.Id = v.Id;
        o.Items[0].Id = v.Id;
        Console.WriteLine(text);
    }
}
```

```csharp after id=4-2
public class Chains
{
    public void Run(
        Order o,
        Owner v)
    {
        var id
            = Guid.NewGuid()
                .ToString();

        var text
            = new Text.StringBuilder()
                .Append(id)
                .ToString();

        o.Id
            = v.Id;

        o
            .Owner
            .Id
            = v.Id;

        o
            .Items[0]
            .Id
            = v.Id;

        Console.WriteLine(text);
    }
}
```

## 5. Braces, statements and control flow

- csf writes Allman braces everywhere: `{` on its own line, at the indent of the line that opens it.
- csf braces the body of every `if`, `else`, `for`, `foreach`, `while`, `do`, `using`, `lock` and `fixed` statement, a single statement included; `else if` stays a chain, and a `using (a) using (b)` chain stays a chain.
- csf writes `do { ... }` with `while (...)` on its own line after the `}`.
- csf keeps an empty method, constructor or type body inline as `{ }`, on the line that ends the signature.
- csf puts a constructor's `: base(...)` or `: this(...)` on its own line below the signature, one level in; the argument list then chops as any other (§ 3).
- csf puts one blank line before and after a `return`, `throw`, `break` or `continue` statement, except at the start or end of a block.
- csf writes a `for` header one clause per line, lined up under `for (`, `for (;;)` apart (§ 3); a `using (...)` or `fixed (...)` header's declaration keeps a value written whole beside `=` while the line fits in 80 columns and splits any other at `=` (§ 3, exception 5), and a header of several declarators hugs the parenthesis as a `for` header's clauses do.
- csf wraps each switch section's statements in braces and indents `case` one level from `switch`, the body one more. Where the braces would hide a name the sections share (a local, a `const`, a local function, a label or a pattern variable declared in one section and used in another or in a `case ... when`), csf declares the local above the switch when that cannot change its meaning (one variable, a type it can prove is not a ref struct, no `const`, `scoped`, array initializer or `stackalloc`, the name used nowhere else in the block), and otherwise leaves the switch as written.
- A comment at the end of a statement header's line stays at the end of that line, and the `{` follows on its own line as it does without the comment: after the `)` of an `if`, `else if`, `for`, `foreach`, `while`, `lock`, `using`, `fixed`, `switch` or `catch` header or of a `when` filter, and after `else`, `do`, `try`, `finally`, `checked`, `unchecked` and `unsafe`. The same holds after the `=>` of a lambda whose body is a block and after an accessor's keyword (`get`, `set`, `init`, `add`, `remove`). Where the `{` was written on the header's line, a comment before it stays on the header's line and a comment after it stays after the `{`. A comment on a line of its own between the header and the `{` stays there, above the `{`; so does one between the two headers of a `using (...) using (...)` chain and one above a `when` filter. After `else // note` the `if` of an `else if` starts the next line.
- A comment at the end of a `case` or `default` label's line stays at the end of that line, above the section's `{`. A comment at the end of the switch's own `{` line or of a section's `}` line stays there, and a comment on a line of its own below the last section stays there, at the labels' indent.
- A comment at the end of a `}` line that a `catch`, a `finally` or a `do`'s `while` follows stays at the end of that line.

```csharp before id=5-1
public class Counter : Base
{
    public Counter(int start) : base(start) { }

    public int Next(int value)
    {
        if (value < 0) return 0;
        do value++; while (value < 10);
        return value;
    }
}
```

```csharp after id=5-1
public class Counter
    : Base
{
    public Counter(
        int start)
        : base(start) { }

    public int Next(
        int value)
    {
        if (value < 0)
        {
            return 0;
        }

        do
        {
            value++;
        }
        while (value < 10);

        return value;
    }
}
```

```csharp before id=5-2
public class Pager
{
    public void Loop(List<int> list, string s)
    {
        for (var i = list.Count; i > 0; i--)
        {
            Step(i);
        }
        for (;;)
        {
            Spin();
        }
        using (var r = Open(s, 1))
        {
            Read(r);
        }
    }

    public unsafe void Pin(byte[] array, string s)
    {
        fixed (byte* p = array)
        {
            Use(p);
        }
        fixed (char* q = GetString(s))
        {
            Use(q);
        }
    }
}
```

```csharp after id=5-2
public class Pager
{
    public void Loop(
        List<int> list,
        string s)
    {
        for (var i = list.Count;
             i > 0;
             i--)
        {
            Step(i);
        }

        for (;;)
        {
            Spin();
        }

        using (var r
            = Open(
                s,
                1))
        {
            Read(r);
        }
    }

    public unsafe void Pin(
        byte[] array,
        string s)
    {
        fixed (byte* p = array)
        {
            Use(p);
        }

        fixed (char* q
            = GetString(s))
        {
            Use(q);
        }
    }
}
```

```csharp before id=5-3
public class Shelf
{
    public int Sort(int count, bool ready)
    {
        if (ready) // only a full shelf is sorted
        {
            count++;
        }
        else // an empty shelf
        {
            count = 0;
        }

        while (count > 3) /* a row holds three */ {
            count--;
        }

        foreach (var title in Titles)
        // the comment keeps its own line
        {
            Read(title);
        }

        try // the catalogue may be missing
        {
            Load();
        }
        catch (IOException) // no catalogue yet
        {
            count = 0;
        }

        return count;
    }
}
```

```csharp after id=5-3
public class Shelf
{
    public int Sort(
        int count,
        bool ready)
    {
        if (ready) // only a full shelf is sorted
        {
            count++;
        }
        else // an empty shelf
        {
            count
                = 0;
        }

        while (count > 3) /* a row holds three */
        {
            count--;
        }

        foreach (var title in Titles)
        // the comment keeps its own line
        {
            Read(title);
        }

        try // the catalogue may be missing
        {
            Load();
        }
        catch (IOException) // no catalogue yet
        {
            count
                = 0;
        }

        return count;
    }
}
```

```csharp before id=5-4
public class Shelf
{
    public int Sort(int count)
    {
        switch (count)
        { // the rows of the shelf
            case 0: // nothing to sort
                Reset();
                break;
            case 1: // a single book
            case 2: // a pair
                Swap(count);
                break;
            default: /* three or more */
                Swap(0);
                break;
            // a shelf never holds less than nothing
        }

        return count;
    }
}
```

```csharp after id=5-4
public class Shelf
{
    public int Sort(
        int count)
    {
        switch (count)
        { // the rows of the shelf
            case 0: // nothing to sort
            {
                Reset();

                break;
            }
            case 1: // a single book
            case 2: // a pair
            {
                Swap(count);

                break;
            }
            default: /* three or more */
            {
                Swap(0);

                break;
            }
            // a shelf never holds less than nothing
        }

        return count;
    }
}
```

```csharp before id=5-5
public class Shelf
{
    public int Count(int count)
    {
        try
        {
            count += Rows();
        } // counted
        catch (IOException)
        {
            count = 0;
        } // nothing to count
        finally
        {
            count++;
        }

        do
        {
            count--;
        } // one row fewer
        while (count > 3);

        return count;
    }
}
```

```csharp after id=5-5
public class Shelf
{
    public int Count(
        int count)
    {
        try
        {
            count
                += Rows();
        } // counted
        catch (IOException)
        {
            count
                = 0;
        } // nothing to count
        finally
        {
            count++;
        }

        do
        {
            count--;
        } // one row fewer
        while (count > 3);

        return count;
    }
}
```

## 6. Members and types

- csf writes a file-scoped namespace (`namespace X;`) in place of a block namespace when the file has exactly one namespace, no type outside it and no nested namespace, and nothing (a `#region`, a comment) sits on the namespace's braces. The name stays on one line at any length; a name the source broke across lines is joined.
- csf keeps `using` directives where they are, at the top of the file or inside the namespace, and orders each run of them: `global using` first, then `using`, then `using static`, then aliases; within each group `System` namespaces first, then the rest, alphabetically. No blank line separates the groups.
- `extern alias` lines stand first, in the order they were written, one per line, with the `using` directives right below them.
- An `enum` without members is written as any type without members is: `enum Kind { }`, and `enum Kind;` stays as it is.
- A comment at the end of a `using` directive's line stays at the end of that line and moves with its directive when the run is ordered. A comment at the end of the `namespace X;` line stays at the end of that line.
- A comment at the end of a type's header line, of its `{` line or of its `}` line stays at the end of that line. The same holds for an `enum`, for a block `namespace`, and for a type declared on one line (`record Row(int Number); // note`). An empty type keeps its braces on lines of their own when its header ends in a `//` comment or a comment follows its `{`.
- A comment on a line of its own above a constructor initializer (`: base(...)`, `: this(...)`) stays above it, at the initializer's indent. A comment at the end of the initializer's line stays at the end of that line.
- csf keeps a method's body in the form it was written, block or expression; a property, indexer or accessor expression body puts `=>` at the start of a new line, one level in, however short the whole, and the body then lays out as a `return` value does (§ 3), except an accessor whose body is an atom, a pair or an assignment of an atom to an atom, which stays on its keyword's line while that fits in 80 columns (`get => _name;`, § 3, exception 11). An auto-property stays inline: `{ get; set; }`.
- csf puts each attribute list on a line of its own above its declaration and splits `[A, B]` and `[A][B]` into one list per attribute; a lambda's attributes stay on the lambda's line (§ 10).
- csf writes one enum member per line, and a trailing comma after the last element of every list the grammar allows one in (§ 12): initializers, collection initializers, collection expressions, anonymous objects, property and list patterns, enum members and switch-expression arms, a list of one element included.
- csf declares one variable per declaration: `int x = 1, y = 2;` becomes two statements, and a field or event with several declarators becomes one member each, in source order.
- csf writes modifiers in one order (§ 12, `modifier_order`) and makes the implicit access modifier explicit (§ 12, `explicit_access`).
- A field, property, event, parameter or local whose type and name do not fit on one line puts the name on the next line, one level in. A type too long by itself breaks inside a `<...>` list of two or more arguments, one argument per line, and the name goes one level deeper than the arguments; a one-argument list never breaks. What follows the name on a line of its own (`= value`, `=> body`) goes one level deeper than the name. A parameter whose line passes 80 columns puts its attribute lists on a line of their own above it, at the parameter's indent.

```csharp before id=6-1
using System.Linq;
using System;
using static System.Math;
using Money = System.Decimal;
using System.Collections.Generic;
namespace Shop.Billing
{
    public class Invoice
    {
        public List<Money> Lines = new();
        public Money Total => Abs(Lines.Where(l => l > 0).Sum());
        public void Print() => Console.WriteLine(Total);
    }
}
```

```csharp after id=6-1
using System;
using System.Collections.Generic;
using System.Linq;
using static System.Math;
using Money = System.Decimal;

namespace Shop.Billing;

public class Invoice
{
    public List<Money> Lines
        = new();

    public Money Total
        => Abs(
            Lines
                .Where(
                    l => l > 0)
                .Sum());

    public void Print()
        => Console.WriteLine(Total);
}
```

```csharp before id=6-2
public class Account
{
    private int _balance, _limit;
    public int Balance => _balance;
    public int Limit { get => _limit; set => _limit = value; }
    public int Add(int amount) => _balance + amount;
}
```

```csharp after id=6-2
public class Account
{
    private int _balance;

    private int _limit;

    public int Balance
        => _balance;

    public int Limit
    {
        get => _limit;
        set => _limit = value;
    }

    public int Add(
        int amount)
        => _balance + amount;
}
```

```csharp before id=6-3
public class AccountService
{
    private readonly IReadOnlyDictionary<CustomerStateKey, CustomerStateValue> _customerStates;
    private readonly IDocumentQueryBuilderFactory<ISubscriptionsPagedQueryBuilder> _queryBuilderFactory;

    public void Record([FromServices] IReadOnlyDictionary<string, AccountTransaction> transactionsByIdentifier) { }
}
```

```csharp after id=6-3
public class AccountService
{
    private readonly IReadOnlyDictionary<CustomerStateKey, CustomerStateValue>
        _customerStates;

    private readonly IDocumentQueryBuilderFactory<ISubscriptionsPagedQueryBuilder>
        _queryBuilderFactory;

    public void Record(
        [FromServices]
        IReadOnlyDictionary<string, AccountTransaction> transactionsByIdentifier) { }
}
```

```csharp before id=6-4
using System.IO; // files of the catalogue
using System; // the base types

namespace Library; // every shelf of the house

using System.Linq; /* only inside this namespace */

public class Catalogue
{
    public int Count(string path)
    {
        Console.WriteLine(path);

        return File.ReadLines(path).Count();
    }
}
```

```csharp after id=6-4
using System; // the base types
using System.IO; // files of the catalogue

namespace Library; // every shelf of the house

using System.Linq; /* only inside this namespace */

public class Catalogue
{
    public int Count(
        string path)
    {
        Console.WriteLine(path);

        return File.ReadLines(path)
            .Count();
    }
}
```

```csharp before id=6-5
public class Shelf // the shelves of one wall
{ // every member is a row
    public int Rows;
} // Shelf

public class Catalogue<TBook> // one catalogue per house
{
}

public record Row(int Number); // a row of a shelf

public enum Wall // the four walls
{ // clockwise
    North,
    East,
} // Wall
```

```csharp after id=6-5
public class Shelf // the shelves of one wall
{ // every member is a row
    public int Rows;
} // Shelf

public class Catalogue<TBook> // one catalogue per house
{
}

public record Row(
    int Number); // a row of a shelf

public enum Wall // the four walls
{ // clockwise
    North,
    East,
} // Wall
```

```csharp before id=6-6
public class Shelf : Furniture
{
    public Shelf(
        int rows)
        // a shelf is as wide as its rows
        : base(rows)
    {
    }

    public Shelf(string name)
        : base(name.Length) // the name's length is the width
    {
    }

    public Shelf(int rows, int width) // two measures
        : base(rows, width)
    {
    }
}
```

```csharp after id=6-6
public class Shelf
    : Furniture
{
    public Shelf(
        int rows)
        // a shelf is as wide as its rows
        : base(rows) { }

    public Shelf(
        string name)
        : base(
            name.Length) // the name's length is the width
    {
    }

    public Shelf(
        int rows,
        int width) // two measures
        : base(
            rows,
            width) { }
}
```

```csharp before id=6-7
extern alias NewLibrary;

using System;
[assembly: CLSCompliant(false), System.Reflection.AssemblyTitle("Shelves")]
public enum Kind;
public enum Wood { };
```

```csharp after id=6-7
extern alias NewLibrary;
using System;

[assembly: CLSCompliant(false)]
[assembly: System.Reflection.AssemblyTitle("Shelves")]

public enum Kind;

public enum Wood { }
```

## 7. Member ordering

csf orders the members of a type (`csf_reorder_members = false` keeps the order written). Enum members and a union's case types are never reordered.

1. **Kind groups**, in this order: `const` fields; `static` fields; instance fields; constructors, by ascending parameter count; properties and indexers; events; the finalizer, operators, conversion operators and methods; nested types.
2. **Within a group other than the methods**, members sort alphabetically by name, except where the order is part of what the code does:
    - **Initialization order.** Field, auto-property and event-field initializers run in the order written. An initializer that may run code (a call, a constructor, a property read, a user-defined operator or conversion, a read of another type's member) keeps its place in the sequence; the initializers between two such anchors sort among themselves. Literals, `default`, `typeof`, `sizeof`, `nameof`, `null!`, lambdas, constants, members of built-in types (`string.Empty`) and built-in operators over those run no code. With a project loaded csf decides this from the compiled code, under every target framework that builds the file; without one the test is syntactic and counts as code what it cannot see through (a conversion to a type that is not built in, a read of another type's member). `new()` and `[]` count as code in both. If keeping the order would put a member in another kind's group, the type is left as written.
    - **Layout.** A struct, and a class marked `[StructLayout(LayoutKind.Sequential)]`, lays its instance storage (fields, event fields, auto-properties, properties that use `field`) out in the order written; when the sort would move any of it, the type is left as written.
3. **Within the methods group** csf applies the newspaper rule: methods that are not strictly `private` come first, alphabetically; a private helper follows the method that uses it (immediately after a sole user; after the lexically last of several users, a use through other helpers counting); a helper's own helpers follow it in turn; private methods no method uses come last, alphabetically, each followed by its helpers. A method uses a helper when it calls it or passes it as a method group (`items.Where(IsValid)`, `Changed += OnChanged`); a name inside `nameof` is not a use. A method that overrides or implements another orders like any other. A use the compilation cannot bind to one method, an overload it can tell apart only by a type it does not know, or a member of a receiver it cannot resolve, is beyond its judgement: every private method the use may mean keeps the place it was written in, and so does every helper those reach; the other methods order around them, as they would with everything resolved. With a project loaded this arises only in code that does not compile; without one (`--no-workspace`) it arises wherever the choice rests on a type outside the base class library.
4. **Local functions** go inside their block in first-use order, each immediately before the statement that first uses it; unused ones go at the end of the block, alphabetically. One whose place would be above a variable it mentions stays where it is (§ 12).

```csharp before id=7-1
public class Ledger : IDisposable
{
    public static Ledger operator +(Ledger a, Ledger b) => a;
    public int this[int i] => i;
    class Inner { }
    ~Ledger() { }
    public event Action Changed;
    public int Total { get; set; }
    public Ledger() { }
    public Ledger(int seed) { }
    int count;
    static readonly int Limit = 10;
    const int Max = 5;
    public void Dispose() { }
}
```

```csharp after id=7-1
public class Ledger
    : IDisposable
{
    private const int Max
        = 5;

    private static readonly int Limit
        = 10;

    private int count;

    public Ledger() { }

    public Ledger(
        int seed) { }

    public int this[
        int i]
        => i;

    public int Total { get; set; }

    public event Action Changed;

    ~Ledger() { }

    public static Ledger operator +(
        Ledger a,
        Ledger b)
        => a;

    public void Dispose() { }

    private class Inner { }
}
```

```csharp before id=7-2
public class Inventory
{
    private static string Plural(int count) => count == 1 ? "1 item" : $"{count} items";
    public string Describe() => $"{Header()}, {Footer()}";
    private string Footer() => Plural(_sum);
    private string Header() => Plural(_count);
    public void Watch() => Changed += OnChanged;
    private void OnChanged() { }
    private void Unused() { }
    private int _count;
    private int _sum;
    public event Action Changed;
}
```

```csharp after id=7-2
public class Inventory
{
    private int _count;

    private int _sum;

    public event Action Changed;

    public string Describe()
        => $"{Header()}, {Footer()}";

    private string Header()
        => Plural(_count);

    private string Footer()
        => Plural(_sum);

    private static string Plural(
        int count)
        => count == 1
        ? "1 item"
        : $"{count} items";

    public void Watch()
        => Changed += OnChanged;

    private void OnChanged() { }

    private void Unused() { }
}
```

```csharp before id=7-3
public class Clock
{
    private readonly int _zone = 1;
    private readonly int _offset = 0;
    private readonly DateTime _started = DateTime.UtcNow;
    private readonly int _beats = 1;
    private readonly int _alarms = 0;
}

public struct Point
{
    public int Y;
    public int X;
}
```

```csharp after id=7-3
public class Clock
{
    private readonly int _offset
        = 0;

    private readonly int _zone
        = 1;

    private readonly DateTime _started
        = DateTime.UtcNow;

    private readonly int _alarms
        = 0;

    private readonly int _beats
        = 1;
}

public struct Point
{
    public int Y;

    public int X;
}
```

## 8. Blank lines

- csf puts one blank line between any two members of a type, bare fields and abstract methods included.
- csf puts one blank line before a block statement (`if`, `for`, `switch`, `try`, ...) and around a `return`, `throw`, `break` or `continue`, except at the start or end of the block.
- csf puts one blank line between a declaration or an expression statement and the statement that follows it.
- csf keeps a line comment with the statement below it and puts one blank line above the comment.
- csf writes no two consecutive blank lines anywhere, and none after an opening brace or before a closing one.
- csf keeps a blank line between two `///` comments above the same construct: without it the two would be one comment.

```csharp before id=8-1
public abstract class Shape
{
    private int _a;
    private int _b;
    public abstract int Area();
    /// <summary>The length of the outline.</summary>

    /// <returns>Never less than zero.</returns>
    public abstract int Perimeter();
    public int Both()
    {
        var total = Area() + Perimeter();
        return total;
    }
}
```

```csharp after id=8-1
public abstract class Shape
{
    private int _a;

    private int _b;

    public abstract int Area();

    public int Both()
    {
        var total
            = Area() + Perimeter();

        return total;
    }

    /// <summary>The length of the outline.</summary>

    /// <returns>Never less than zero.</returns>
    public abstract int Perimeter();
}
```

## 9. Operators, expressions and parentheses

- csf writes a pair, two atoms joined by one operator, whichever operator, whole on one line while that line fits in 80 columns, and every other binary chain broken with the operator at the start of each continuation line, at the statement's continuation level, one level in from the line the statement starts on, in every position and at any width (§ 3); where there is no statement continuation line (an argument, an arm's result) the operator lines are one level in from the line the chain starts on, and a later operand's own chain steps one level past its operator line. A chain holding a `//` comment after one of its operands, or a comment before one of its operators, breaks however short, so the comment keeps its place; a comment after the last operand follows the whole expression and leaves a pair whole (`x > 0 /* positive */`). An `=` starts its continuation line (§ 3); a `=>` in a property or accessor starts its line (§ 6); a lambda's `=>` stays on its parameter line (§ 10).
- csf removes parentheses that cannot change the meaning of an expression (§ 12, `strip_redundant_parens`) and keeps all other parentheses as written.
- csf writes standard spacing: no space inside `()`, `[]` or `<>`; one space around every binary operator and around `=>`; none after a unary operator; one after `,` and `;`; one inside the braces of an initializer.

```csharp before id=9-1
public class Physics
{
    public double Energy(double mass, double velocity, double height, double gravity)
    {
        var kinetic = (0.5 * mass) * (velocity * velocity);
        var potential = mass*gravity*height;
        return kinetic + potential + mass * gravity * height * velocity * velocity * 0.5 + 1;
    }
}
```

```csharp after id=9-1
public class Physics
{
    public double Energy(
        double mass,
        double velocity,
        double height,
        double gravity)
    {
        var kinetic
            = (0.5 * mass)
            * (velocity * velocity);

        var potential
            = mass
            * gravity
            * height;

        return kinetic
            + potential
            + mass
                * gravity
                * height
                * velocity
                * velocity
                * 0.5
            + 1;
    }
}
```

- A sign before a value that starts with the same sign keeps one space between the two, `- -x`, `+ +x`, `- --x`: without it they would read as `--` or `++`.

## 10. Lambdas

- csf drops the parentheses around a lambda's single parameter when they carry nothing, `(x) =>` becomes `x =>` (§ 12), and keeps every other parameter form and the body form, block or expression, as written.
- csf puts a lambda's `=>` on its parameter line and starts the body after it: an expression body lays out as a `return` value does, its continuation lines one level in from the lambda's own line (§ 3); when its parameter list breaks, one level in from the line its `) =>` ends, as any construct continues one level in from the line it starts on (`(a,` / ` b) => Make(` / `     a,`; `= (a,` / `   b) => Make(` / `       a,`); a block body opens `{` on the next line at the indent of the line the lambda starts on and closes `}` there, as any Allman block does (§ 5).
- A parenthesized parameter list of two or more parameters chops whatever the width (§ 3), hugged to its parentheses: the first parameter beside `(`, each later one on a line of its own lined up with it one column inside `(`, `) =>` ending the last with the body after it (`Combine(` / `    (x,` / `     y) => x + y)`; § 2). Where lining up would pass 80 columns and the method form fits (§ 2), and always with a comment after `(` or above the first parameter, after the last or before `)`, or a directive among the parameters, the list chops as a method's does, `(` ending the line, one parameter per line one level in. An empty `()` stays inline, and a single parameter is one part that stays on the line, typed or not (`x =>`, `(int x) =>`, `(ref int x) =>`). Attributes, modifiers and a return type stay on the first line, and a lambda's attributes stay on its line (`[Authorize] () => "secret"`).
- An anonymous method lays out the same way: `delegate (` ends the line when it has parameters, and its block opens `{` on the next line at the indent of the line that starts it.
- A lambda that is the only argument of a call stays beside `(` when its body is an atom and the line fits in 80 columns (`.Where(p => p.IsActive)`; § 3, exception 9); otherwise it chops like any argument (`.Where(` / `    p => p.Age >= 18)`), a block-bodied one included.

```csharp before id=10-1
public class Filters
{
    public List<int> Positive(List<int> values)
    {
        return values.Where(x => x > 0).Select(x => { var doubled = x * 2; return doubled; }).ToList();
    }

    public Func<int, int, int> Pick = (firstOperandWithALongName, secondOperandWithALongName) => firstOperandWithALongName;
}
```

```csharp after id=10-1
public class Filters
{
    public Func<int, int, int> Pick
        = (firstOperandWithALongName,
           secondOperandWithALongName) => firstOperandWithALongName;

    public List<int> Positive(
        List<int> values)
    {
        return values
            .Where(
                x => x > 0)
            .Select(
                x =>
                {
                    var doubled
                        = x * 2;

                    return doubled;
                })
            .ToList();
    }
}
```

```csharp before id=10-2
public class Handlers
{
    public void Run(List<int> items, Func<int, int, int> combine)
    {
        items.ForEach(x => { Use(x); });
        if (Check(x => { return x > 0; }))
        {
            Register((key, value) => key + value);
        }
    }
}
```

```csharp after id=10-2
public class Handlers
{
    public void Run(
        List<int> items,
        Func<int, int, int> combine)
    {
        items.ForEach(
            x =>
            {
                Use(x);
            });

        if (Check(
            x =>
            {
                return x > 0;
            }))
        {
            Register(
                (key,
                 value) => key + value);
        }
    }
}
```

```csharp before id=10-3
public class Rules
{
    public object Build(RuleBuilder ruleBuilder)
    {
        Func<int, int, int> combine = (left, right) => Merge(left, right);
        return ruleBuilder.MustAsync((instance, loginPolicy, context, cancellationToken) => AreMeetableAsync(Allowed(instance), context, loginPolicy, cancellationToken));
    }
}
```

```csharp after id=10-3
public class Rules
{
    public object Build(
        RuleBuilder ruleBuilder)
    {
        Func<int, int, int> combine
            = (left,
               right) => Merge(
                   left,
                   right);

        return ruleBuilder.MustAsync(
            (instance,
             loginPolicy,
             context,
             cancellationToken) => AreMeetableAsync(
                 Allowed(instance),
                 context,
                 loginPolicy,
                 cancellationToken));
    }
}
```

## 11. Naming

csf renames nothing. A private field without an underscore, a `Task`-returning method without an `Async` suffix, a boolean without an `Is` prefix and a test method named `Method_Scenario_Expectation` are all left as written; only the implicit access modifier is added (§ 12).

```csharp before id=11-1
class Timer
{
    int count;
    Task Load() => Task.CompletedTask;
    bool ready;
}
```

```csharp after id=11-1
internal class Timer
{
    private int count;

    private bool ready;

    private Task Load()
        => Task.CompletedTask;
}
```

## 12. Mechanical rewrites

Beyond layout, csf changes the code itself with the rewrites below. Each rule that has an id can be switched off for the files an `.editorconfig` section matches with `csf_rule_<id> = false` (and back on with `= true`); `csf_reorder_members` and `csf_reorder_parameters` switch the two reorders off for the whole run, and `csf_reorder_parameters = internal` keeps the signatures that code outside the repository can call. A rule that needs a loaded project says so; every other rule runs on a lone file too, which csf binds against the base class library with the SDK's implicit usings (`System`, `System.Collections.Generic`, `System.IO`, `System.Linq`, `System.Net.Http`, `System.Threading`, `System.Threading.Tasks`) as global usings, a namespace the file imports itself left out, so every framework name resolves and only a name that binds to nothing there (a type of the project's own, or one from a package) is read by its casing where the chain layout asks what a receiver is (§ 4), and where that binding falls short of a decision the rule leaves as written what it cannot judge rather than guess (member ordering, § 7 step 3). csf never writes syntax the project's language version lacks (collection expressions need C# 12, raw strings C# 11, `new()` and a bare type pattern C# 9, switch expressions and `default` C# 8); a project that targets several frameworks gets only what the oldest of them compiles.

A rewrite that has no place for a comment, a directive or the code an `#if` switches off inside the code it replaces leaves that one place as it is written, and rewrites the others.

```csharp before id=12-0
public class Shelf
{
    private readonly List<int> _rows = new /* empty at first */ List<int>();

    private readonly List<int> _taken = new List<int>();
}
```

```csharp after id=12-0
public class Shelf
{
    private readonly List<int> _rows
        = new /* empty at first */ List<int>();

    private readonly List<int> _taken
        = new();
}
```

### Explicit access modifier (`csf_rule_explicit_access`)

csf writes the implicit access modifier: `internal` on a top-level type, `private` on a member, a nested type included. Interface members, enum members, static constructors, finalizers, operators and explicit interface implementations have no access slot and are left alone.

```csharp before id=12-1
class Widget
{
    int _size;
    void Resize() { }
    enum Kind { Small, Large }
}
```

```csharp after id=12-1
internal class Widget
{
    private int _size;

    private void Resize() { }

    private enum Kind
    {
        Small,
        Large,
    }
}
```

### Modifier order (`csf_rule_modifier_order`)

csf writes modifiers in this order: `public`, `internal`, `protected`, `private`, `virtual`, `extern`, `override`, `abstract`, `closed`, `new`, `static`, `async`, `sealed`, `unsafe`, `volatile`, `readonly`, `file`, `required`. Any other keyword (`partial`) keeps its place at the end.

A comment between two modifiers moves with the one it stands beside. Modifiers with a directive between them keep their order.

```csharp before id=12-2
public class Config
{
    readonly static private int _max = 1;
    async static public Task RunAsync() { }
}
```

```csharp after id=12-2
public class Config
{
    private static readonly int _max
        = 1;

    public static async Task RunAsync() { }
}
```

### File-scoped namespace

csf rewrites `namespace X { ... }` to `namespace X;` under the conditions of § 6.

```csharp before id=12-3
namespace Shop.Billing
{
    public class Invoice
    {
    }
}
```

```csharp after id=12-3
namespace Shop.Billing;

public class Invoice { }
```

### One attribute per list

csf splits an attribute list holding several attributes into one list per attribute, each keeping the target specifier (`field:`, `return:`, `assembly:`), wherever the list stands: on a type, a member, an accessor, a local function, an assembly or a module.

```csharp before id=12-4
[Serializable][Obsolete]
public class Legacy
{
    [field: NonSerialized][JsonIgnore] public int Count;
}
```

```csharp after id=12-4
[Serializable]
[Obsolete]
public class Legacy
{
    [field: NonSerialized]
    [JsonIgnore]
    public int Count;
}
```

### One variable per declaration

csf splits a local, field or event declaration with several declarators into one declaration per variable, in source order, each keeping the attributes, modifiers and type and its own initializer.

```csharp before id=12-5
public class Pair
{
    private int _a = 1, _b;

    public void Reset()
    {
        int x = 1, y = 2;
    }
}
```

```csharp after id=12-5
public class Pair
{
    private int _a
        = 1;

    private int _b;

    public void Reset()
    {
        var x
            = 1;

        var y
            = 2;
    }
}
```

### Trailing comma

csf adds a trailing comma after the last element of an initializer, a collection initializer, a collection expression, an anonymous object, a property pattern, a list pattern, an enum's members and a switch expression's arms, a list of one element included. Argument, parameter, tuple and type-argument lists take none (the grammar allows none), and nor does the `{ key, value }` element of a dictionary initializer (CS1525).

```csharp before id=12-6
public class Catalogue
{
    public int[] Sizes = { 1, 2, 3 };
    public Order First = new Order { Id = 1, Name = "first" };
}

public enum Kind { Small, Large }
```

```csharp after id=12-6
public class Catalogue
{
    public int[] Sizes
        =
        [
            1,
            2,
            3,
        ];

    public Order First
        = new()
        {
            Id = 1,
            Name = "first",
        };
}

public enum Kind
{
    Small,
    Large,
}
```

### Empty object initializer

csf drops an empty `{ }` from an object creation that has an argument list: `new Point(0, 0) { }` becomes `new Point(0, 0)`. An initializer with members, and `new Point { }` without parentheses, stay.

```csharp before id=12-7
public class Points
{
    public Point Origin()
    {
        return new Point(0, 0) { };
    }
}
```

```csharp after id=12-7
public class Points
{
    public Point Origin()
    {
        return new Point(
            0,
            0);
    }
}
```

### Empty property pattern

csf drops an empty `{ }` from a pattern that still says what it matches: `Point(1, 2) { }` becomes `Point(1, 2)`, `x is Point { }` becomes `x is Point` and `x is Point { } p` becomes `x is Point p`, each matching exactly the values the original did. A bare `{ }`, with or without a designation, is the not-null test and stays, as does a `{ }` holding a comment. A type alone outside an `is` (`case Point:`) is a C# 9 type pattern, so below C# 9 that form keeps its braces.

```csharp before id=12-39
public class Points
{
    public int Classify(object o)
    {
        if (o is Point(0, 0) { })
        {
            return 0;
        }

        return o switch
        {
            Point { } p when p.X > 0 => 1,
            Point { } => 2,
            { } => 3,
            _ => 4,
        };
    }
}
```

```csharp after id=12-39
public class Points
{
    public int Classify(
        object o)
    {
        if (o is Point(0,
                       0))
        {
            return 0;
        }

        return o switch
        {
            Point p when p.X > 0 => 1,
            Point => 2,
            { } => 3,
            _ => 4,
        };
    }
}
```

### Redundant empty statement

csf drops a stray `;` that stands as a statement of its own in a block. An empty statement that is a loop's or `if`'s body (`while (Probe()) ;`), one after a label, and one carrying a comment stay.

```csharp before id=12-8
public class Engine
{
    public void Cycle()
    {
        Start(); ;
        Stop();
    }
}
```

```csharp after id=12-8
public class Engine
{
    public void Cycle()
    {
        Start();

        Stop();
    }
}
```

### Lambda parameter parentheses

csf drops the parentheses around a lambda's single parameter when they carry nothing: `(x) => x` becomes `x => x`. They stay where the grammar needs them, around a typed parameter, a modifier, a default or an attribute (`(int x) => x`, `(ref int x) => x`) and on a lambda with its own attributes or an explicit return type, and where a comment sits inside them.

```csharp before id=12-38
public class Handlers
{
    public void Run(List<int> items)
    {
        Register((x) => x.Id);
        var one = (x) => x;
        var typed = (int x) => x;
        var pair = (x, y) => x + y;
    }
}
```

```csharp after id=12-38
public class Handlers
{
    public void Run(
        List<int> items)
    {
        Register(x => x.Id);

        var one
            = x => x;

        var typed
            = (int x) => x;

        var pair
            = (x,
               y) => x + y;
    }
}
```

### Braces on embedded statements

csf wraps the bare body of an `if`, `else`, `for`, `foreach`, `while`, `do`, `lock`, `fixed` or `using` statement in a block (§ 5).

```csharp before id=12-9
public class Loop
{
    public int Count(int n)
    {
        if (n < 0) return 0;
        while (n > 10) n--;
        return n;
    }
}
```

```csharp after id=12-9
public class Loop
{
    public int Count(
        int n)
    {
        if (n < 0)
        {
            return 0;
        }

        while (n > 10)
        {
            n--;
        }

        return n;
    }
}
```

### Braces on switch sections

csf wraps each switch section's statements in a block (§ 5). A local that two sections share is declared above the switch when that is provably sound, as below; otherwise the switch is left as written.

```csharp before id=12-10
public class Till
{
    public string Ring(int code)
    {
        switch (code)
        {
            case 1:
                string text = "one";
                return text;
            case 2:
                text = "two";
                return text;
            default:
                return "none";
        }
    }
}
```

```csharp after id=12-10
public class Till
{
    public string Ring(
        int code)
    {
        string text;

        switch (code)
        {
            case 1:
            {
                text
                    = "one";

                return text;
            }
            case 2:
            {
                text
                    = "two";

                return text;
            }
            default:
            {
                return "none";
            }
        }
    }
}
```

### Local function placement

csf moves each local function to just before the statement that first uses it; a local function nothing in the block uses goes to the end of the block, alphabetically (§ 7).

A use is a mention that can mean the function: a member of the same name (`server.Load()`), a named argument, a member an initializer or a pattern names, a label, a type, and a name a lambda or another local function declares again are none.

A local function cannot stand above a variable of the block that it mentions (CS0841), and code may well call it first: a `const` or a variable the function only assigns can be declared after the call. When the statement that first uses a local function stands above such a variable, the function's own or one of a local function it calls, csf leaves the function where it is.

```csharp before id=12-11
public class Runner
{
    public void Run()
    {
        Prepare();
        Go();
        void Go() { }
        void Prepare() { }
        void Spare() { }
    }
}
```

```csharp after id=12-11
public class Runner
{
    public void Run()
    {
        void Prepare() { }

        Prepare();

        void Go() { }

        Go();

        void Spare() { }
    }
}
```

```csharp before id=12-42
public class Runner
{
    public int Run(Server server)
    {
        var loaded = server.Load();
        var extra = 2;
        var padded = Pad(loaded);
        const int Width = 8;
        return padded + Load();
        int Load() => extra;
        int Pad(int size) => size + Width;
    }
}
```

```csharp after id=12-42
public class Runner
{
    public int Run(
        Server server)
    {
        var loaded
            = server.Load();

        var extra
            = 2;

        var padded
            = Pad(loaded);

        const int Width
            = 8;

        int Load()
            => extra;

        return padded + Load();

        int Pad(
            int size)
            => size + Width;
    }
}
```

### Using directive order

csf sorts each run of `using` directives as § 6 describes. A run that holds a conditional directive (`#if`) is left in its order.

```csharp before id=12-12
using System.Text;
using System;
using System.Collections.Generic;

public class Notes
{
    public List<StringBuilder> Items = new();
    public DateTime When;
}
```

```csharp after id=12-12
using System;
using System.Collections.Generic;
using System.Text;

public class Notes
{
    public List<StringBuilder> Items
        = new();

    public DateTime When;
}
```

### Switch case order

csf sorts the case labels of a switch statement and the arms of a switch expression alphabetically, `default:` and `_` last, when every label is a constant and no section falls through, carries a `when` clause, a pattern or a `goto case`; any other switch keeps its order.

```csharp before id=12-13
public class Codes
{
    public int Rank(string code)
    {
        return code switch { "b" => 2, "a" => 1, _ => 0 };
    }

    public void Log(string code)
    {
        switch (code)
        {
            case "b":
                Write("b");
                break;
            case "a":
                Write("a");
                break;
            default:
                Write("?");
                break;
        }
    }
}
```

```csharp after id=12-13
public class Codes
{
    public void Log(
        string code)
    {
        switch (code)
        {
            case "a":
            {
                Write("a");

                break;
            }
            case "b":
            {
                Write("b");

                break;
            }
            default:
            {
                Write("?");

                break;
            }
        }
    }

    public int Rank(
        string code)
    {
        return code switch
        {
            "a" => 1,
            "b" => 2,
            _ => 0,
        };
    }
}
```

### Canonical TODO marker

csf writes a `todo`, `fixme`, `hack` or `xxx` marker in upper case with one space after `//`.

```csharp before id=12-14
public class Parser
{
    // todo: rename
    //FIXME handle the empty case
    public void Parse() { } // Hack: temporary
}
```

```csharp after id=12-14
public class Parser
{
    // TODO: rename
    // FIXME handle the empty case
    public void Parse() { } // HACK: temporary
}
```

### Member reorder (`csf_reorder_members`)

csf orders a type's members as § 7 describes; the examples are there.

### Parameter reorder (`csf_reorder_parameters`)

This rule needs a loaded project. csf sorts a method's, constructor's or indexer's parameters alphabetically, required parameters before optional ones, a `CancellationToken` last within its group, a `this` receiver first and a `params` array last, and rewrites every call, in every project of the solution and of the repository that reaches the declaration, to match. A signature is reordered only when csf can rewrite every call to it: a method the compiler calls by pattern (`Slice`, `GetEnumerator`, the query operators, an interpolated string handler's members), a member of a type a `typeof` or a `[DynamicallyAccessedMembers]` type argument hands to reflection, a parameter an `[InterpolatedStringHandlerArgument]` reads, a call whose arguments would run in another order where that can matter (`Area(reader.Next(), reader.Next())`), code no compilation builds, a file csf leaves unchanged (a skip marker, a generated file, mixed line endings) and a reference that binds to nothing all keep their order, with their whole override family. So does every signature of a project whose callers csf could not all see, with every family it takes part in: a project outside the repositories csf scanned for consumers (another repository, a submodule of a scanned one included, or none while the formatted files have one; with no repository at all, a project that is in one), and every project such a project references, which its unseen neighbours can reference too. A caller outside the files being formatted is written with only its call-site edits.

csf does not rewrite Razor views, so a method, constructor or indexer that a `.cshtml` or `.razor` file in a project's folder could call keeps its order too, and the run says how many and names the first five, each with a view that could call it. A view is not bound: a call counts by its name and its number of arguments, against what the view's project references. The word on a button, a name in a `nameof` and a call that passes nothing (`Between()`) or names every argument hold nothing. A view that a project links from outside every project's folder is not read.

Nor is a signature sorted into code that would not compile or would call another method. Two overloads whose sorted parameters would be one signature both stay as written, on one type or on a type and its base, and so do two that a call could then fit equally well; and a method that a type inherits and implements an interface member with keeps its order together with that member when the two would sort differently.

```csharp before id=12-15 workspace
namespace Orchard;

public class Scales
{
    public int Weigh(int pears, int apples, string note = "", CancellationToken token = default)
    {
        return apples + pears;
    }

    public int Both()
    {
        return Weigh(1, 2) + Weigh(3, 4, "late");
    }
}
```

```csharp after id=12-15
namespace Orchard;

public class Scales
{
    public int Both()
    {
        return Weigh(
            2,
            1)
            + Weigh(
                4,
                3,
                "late");
    }

    public int Weigh(
        int apples,
        int pears,
        string note = "",
        CancellationToken token = default)
    {
        return apples + pears;
    }
}
```

Both `Send` would sort into `Send(bool, int, string)`, so they keep their order; `Pack` is sorted:

```csharp before id=12-41 workspace
namespace Orchard;

public class Post
{
    public string Pack(int size, string name)
    {
        return name + size;
    }

    public string Send(int to, string what, bool now)
    {
        return what + to + now;
    }

    public string Send(string what, bool now, int to)
    {
        return what + now + to;
    }
}
```

```csharp after id=12-41
namespace Orchard;

public class Post
{
    public string Pack(
        string name,
        int size)
    {
        return $"{name}{size}";
    }

    public string Send(
        int to,
        string what,
        bool now)
    {
        return $"{what}{to}{now}";
    }

    public string Send(
        string what,
        bool now,
        int to)
    {
        return $"{what}{now}{to}";
    }
}
```

`csf_reorder_parameters = internal` is the value for a repository whose callers are in repositories csf does not see, a library that ships as a package: no rewrite reaches such a caller, and where two parameters share a type it would go on compiling with its arguments swapped. Under it every signature that code outside the repository can call keeps its order: one that is not private, internal or private protected and sits in no type that is. A protected member counts, since a type outside can derive from its type and call it; `InternalsVisibleTo` is not read; a local function never counts, and an explicit interface implementation counts as the member it implements. The whole family keeps its order with it, so a public method holds the internal interface member it implements, and that member's other implementations; so does a family a type ties to it, the method a type inherits and implements an interface member with. Every other signature is sorted and its calls rewritten as under `true`. csf says on stderr, once per run, how many signatures the value kept. Of the values the files of one run resolve to, the one that keeps most decides for the whole run: `false`, then `internal`, then `true`; any other value is read as `true`.

```csharp before id=12-40 workspace csf_reorder_parameters=internal
namespace Orchard;

public static class Files
{
    public static string Move(string source, string destination)
    {
        return Record(source, destination);
    }

    internal static string Record(string source, string destination)
    {
        return source + " -> " + destination;
    }
}
```

```csharp after id=12-40
namespace Orchard;

public static class Files
{
    public static string Move(
        string source,
        string destination)
    {
        return Record(
            destination,
            source);
    }

    internal static string Record(
        string destination,
        string source)
    {
        return $"{source} -> {destination}";
    }
}
```

### Re-cut string pieces (`csf_rule_recut_string_pieces`)

Where csf's indent puts a piece of a string the source already cut into `+` pieces past 80 columns, the words that no longer fit move to the start of the next piece, or into a new piece after the last. A cut the source made inside a word, or at a line break, stays; a string with its own `\n` breaks is cut only at them; a string not in pieces is never cut and no two pieces are joined; verbatim and raw pieces, non-literal operands and a chain with a comment or directive in it stay as written. A re-cut is kept only when fewer lines run past 80, none further, and the value is unchanged. A string in two pieces is a pair (§ 3) and sits on one line while that line fits in 80 columns, one piece per line past it; each piece is judged as if it had the line a cut would give it, a piece too long for that line is cut into a new one, and the three or more pieces then break one per line.

```csharp before id=12-16
public class Messages
{
    public void Report(bool verbose)
    {
        if (verbose)
        {
            Write("The configuration file could not be found in any of the paths " +
                "given on the command line, so the built-in defaults are used instead.");
        }
    }
}
```

```csharp after id=12-16
public class Messages
{
    public void Report(
        bool verbose)
    {
        if (!verbose)
        {
            return;
        }

        Write(
            "The configuration file could not be found in any of the paths "
                + "given on the command line, so the "
                + "built-in defaults are used instead.");
    }
}
```

### Call-site order (`alphabetize_call_sites`)

csf sorts named arguments, the members of an object or `with` initializer and an attribute's named arguments by name where that cannot change what the code runs: the call binds, no argument that moves past another can matter to it (one of them is a constant, a lambda, `typeof`, `default` or an `out` variable, or both are free of side effects); an initializer's targets are fields or auto-properties declared in source that are not virtual, abstract or overrides, no value is a nested initializer, and an indexer target keeps its order; an attribute's property settings sort among themselves after its constructor arguments. A list with a comment among its items keeps its order.

```csharp before id=12-17
public class Order
{
    public int Id;
    public string Name = "";
}

public class Mailer
{
    public void Send()
    {
        Deliver(text: "hello", copies: 2, duplex: true);
        var order = new Order { Name = "first", Id = 1 };
    }

    private void Deliver(string text, int copies, bool duplex) { }
}
```

```csharp after id=12-17
public class Order
{
    public int Id;

    public string Name
        = "";
}

public class Mailer
{
    public void Send()
    {
        Deliver(
            copies: 2,
            duplex: true,
            text: "hello");

        Order order
            = new()
            {
                Id = 1,
                Name = "first",
            };
    }

    private void Deliver(
        string text,
        int copies,
        bool duplex) { }
}
```

### Array initializer to collection expression (`array_initializer_to_collection`)

csf rewrites the array initializer of a field, property or local declaration, `int[] primes = { 2, 3 };`, to a collection expression, `int[] primes = [2, 3];`, when the project's language version is C# 12 or later; below it the braces stay. The initializer of a multi-dimensional array (`int[,] grid = { { 1, 2 }, { 3, 4 } }`) stays too: a collection expression cannot build one. The value then lays out as a collection expression does (§ 3).

```csharp before id=12-36
public class Primes
{
    public int[] Small = { 2, 3, 5 };
    public int[,] Grid = { { 1, 2 }, { 3, 4 } };

    public int[] First()
    {
        int[] first = { 2 };
        return first;
    }
}
```

```csharp after id=12-36
public class Primes
{
    public int[] Small
        =
        [
            2,
            3,
            5,
        ];

    public int[,] Grid
        =
        {
            {
                1,
                2,
            },
            {
                3,
                4,
            },
        };

    public int[] First()
    {
        int[] first
            =
            [
                2,
            ];

        return first;
    }
}
```

### Compound assignment (`compound_assignment`)

csf folds `x = x OP y` into `x OP= y` for `+ - * / % & | ^ << >>` when the target is a name or a chain of names, the same on both sides, and `OP=` would not call a user-defined compound assignment operator (C# 14).

```csharp before id=12-18
public class Tally
{
    private int _total;

    public void Add(int amount)
    {
        _total = _total + amount;
        _total = _total * 2;
    }
}
```

```csharp after id=12-18
public class Tally
{
    private int _total;

    public void Add(
        int amount)
    {
        _total
            += amount;

        _total
            *= 2;
    }
}
```

### String concatenation to interpolation (`concat_to_interpolation`)

csf merges a `+` chain of strings into one interpolated string when the merged line fits in 80 columns, no literal piece holds `{` or `}` (a logging template keeps its pieces), and every piece that would become a hole formats the same either way: a string, char, bool, built-in number, decimal, enum, `DateTime`, `DateTimeOffset`, `TimeSpan`, `Guid`, `DateOnly`, `TimeOnly`, a nullable of those, or a struct or sealed class that implements neither `IFormattable` nor `ISpanFormattable`. An `object`, an interface, an unsealed class or a type parameter keeps the concatenation.

```csharp before id=12-19
public class Notices
{
    public string Greeting(string name)
    {
        return "Hello " + name + ", welcome back.";
    }

    public string Locked(string name)
    {
        return "The account named " + name + " has been locked after too many failed attempts";
    }

    public string Template(string count)
    {
        return "Processed {Count} items for " + count;
    }
}
```

```csharp after id=12-19
public class Notices
{
    public string Greeting(
        string name)
    {
        return $"Hello {name}, welcome back.";
    }

    public string Locked(
        string name)
    {
        return "The account named "
            + name
            + " has been locked after too many failed attempts";
    }

    public string Template(
        string count)
    {
        return "Processed {Count} items for " + count;
    }
}
```

### Guard clause (`invert_if`)

When an `if` block is the whole remainder of a `void` method or local function, csf inverts the condition, returns early, and lifts the block's statements out, repeating until the happy path is at the method's indent.

```csharp before id=12-20
public class Notifier
{
    public void Notify(bool enabled)
    {
        if (enabled)
        {
            Prepare();
            Send();
        }
    }
}
```

```csharp after id=12-20
public class Notifier
{
    public void Notify(
        bool enabled)
    {
        if (!enabled)
        {
            return;
        }

        Prepare();

        Send();
    }
}
```

### LINQ query to method syntax (`linq_query_to_method`)

csf rewrites a query expression into method calls. It keeps a query with a transparent identifier it cannot rewrite mechanically (a `let`, a second `from`, a `join`, a `group … by`, an `into`), a degenerate `from x in e select x` (which is `e.Select(x => x)`, not `e`), and a query with a typed range variable (`from int x in e`, a `Cast<int>()`). A query it keeps lays out as § 3 says: `from` on the line the query starts on, every later clause on a line of its own one level in, each clause's value breaking from its clause's line as it would anywhere, a comment after a clause staying on its line and a comment of its own between clauses keeping its line at the clauses' level.

```csharp before id=12-21
using System.Collections.Generic;
using System.Linq;

public class Numbers
{
    public IEnumerable<int> Doubled(IEnumerable<int> values)
    {
        return from v in values where v > 0 select v * 2;
    }
}
```

```csharp after id=12-21
using System.Collections.Generic;
using System.Linq;

public class Numbers
{
    public IEnumerable<int> Doubled(
        IEnumerable<int> values)
    {
        return values
            .Where(
                v => v > 0)
            .Select(
                v => v * 2);
    }
}
```

```csharp before id=12-37
using System.Collections.Generic;
using System.Linq;

public class Orders
{
    public IEnumerable<object> Joined(IEnumerable<Order> orders, IEnumerable<Line> lines)
    {
        return from o in orders join l in lines on o.Id equals l.OrderId where o.Ok orderby o.Id descending, l.Sku select new { o, l };
    }

    public IEnumerable<int> Counted(IEnumerable<Order> orders)
    {
        return from o in orders group o by o.Kind into g select g.Count();
    }
}
```

```csharp after id=12-37
using System.Collections.Generic;
using System.Linq;

public class Orders
{
    public IEnumerable<int> Counted(
        IEnumerable<Order> orders)
    {
        return from o in orders
            group o by o.Kind into g
            select g.Count();
    }

    public IEnumerable<object> Joined(
        IEnumerable<Order> orders,
        IEnumerable<Line> lines)
    {
        return from o in orders
            join l in lines on o.Id equals l.OrderId
            where o.Ok
            orderby o.Id descending,
                l.Sku
            select new
            {
                o,
                l,
            };
    }
}
```

### Long string to raw string (`long_string_to_raw`)

csf turns a regular string literal longer than 80 columns into a single-line raw string `"""..."""` only when that drops escapes: the literal holds `\"`, `\\` or `\'` and no other escape. A plain long string stays; so does one with a `\u`, `\U` or `\x` escape, one with a control character, and one that starts or ends with `"`.

```csharp before id=12-22
public class Messages
{
    public const string Plain = "this sentence is long enough to run well past the eighty column budget on a line of its own";
    public const string Path = "copy \"C:\\Program Files\\Orchard\\settings.json\" to the backup folder before you upgrade";
}
```

```csharp after id=12-22
public class Messages
{
    public const string Path
        = """copy "C:\Program Files\Orchard\settings.json" to the backup folder before you upgrade""";

    public const string Plain
        = "this sentence is long enough to run well past the eighty column budget on a line of its own";
}
```

### Null check to pattern (`null_check_to_pattern`)

csf rewrites `x == null` to `x is null` and `x != null` to `x is not null`.

```csharp before id=12-23
public class Checks
{
    public bool HasName(string name)
    {
        return name != null;
    }

    public bool IsEmpty(string text)
    {
        return text == null;
    }
}
```

```csharp after id=12-23
public class Checks
{
    public bool HasName(
        string name)
    {
        return name is not null;
    }

    public bool IsEmpty(
        string text)
    {
        return text is null;
    }
}
```

### Redundant `base.` (`redundant_base_qualifier`)

csf drops a `base.` when the bare name binds to the same member. It keeps `base.` on a member a class below the call could still override (virtual, abstract, or an override not sealed) unless the calling class is sealed or a struct, since `base.M()` calls that member and `M()` the run-time type's override.

```csharp before id=12-24
public class Animal
{
    public string Name = "";
    public virtual string Sound() => "";
}

public class Dog : Animal
{
    public override string Sound() => "woof";
    public string Describe() => base.Name + base.Sound();
}
```

```csharp after id=12-24
public class Animal
{
    public string Name
        = "";

    public virtual string Sound()
        => "";
}

public class Dog
    : Animal
{
    public string Describe()
        => Name + base.Sound();

    public override string Sound()
        => "woof";
}
```

### Redundant cast (`redundant_cast`)

csf drops a cast to the type the value already has, nullable annotation included. In a project that targets several frameworks the cast goes only when it is an identity cast under every one of them; when any framework's reference assemblies are approximated by the host's, reference-type casts stay.

```csharp before id=12-25
public class Scales
{
    public int Weigh(int apples)
    {
        int count = (int)apples;
        return count;
    }
}
```

```csharp after id=12-25
public class Scales
{
    public int Weigh(
        int apples)
    {
        var count
            = apples;

        return count;
    }
}
```

### Redundant `else` (`redundant_else`)

When every path through an `if` branch ends in `return`, `throw`, `break` or `continue`, csf drops the `else` and dedents its body to follow the `if`.

```csharp before id=12-26
public class Doors
{
    public string State(bool open)
    {
        if (open)
        {
            return "open";
        }
        else
        {
            return "closed";
        }
    }
}
```

```csharp after id=12-26
public class Doors
{
    public string State(
        bool open)
    {
        if (open)
        {
            return "open";
        }

        return "closed";
    }
}
```

### Redundant null-forgiving `!` (`redundant_null_forgiving`)

csf drops a `!` that suppresses no warning: on a value that is provably non-null in its context. The multi-framework and approximated-reference rules of `redundant_cast` apply.

```csharp before id=12-27
public class Lengths
{
    public int Measure()
    {
        int count = 0;
        return count!;
    }
}
```

```csharp after id=12-27
public class Lengths
{
    public int Measure()
    {
        var count
            = 0;

        return count;
    }
}
```

### Redundant parentheses (`strip_redundant_parens`)

csf drops parentheses that cannot change precedence, associativity or meaning: around a whole `return` value, doubled parentheses, parentheses around a single primary expression. It keeps parentheses around a null-conditional access that is the receiver of a member access, call, element access, `!`, `++`, `--` or `?.` (`(name?.Length).Equals(null)`), and wherever the text without them would parse as something else (`F((a < b), c > (d))`). Where only the parentheses separated the expression from a word, a space takes their place (`return(x)` becomes `return x`).

```csharp before id=12-28
public class Sums
{
    public int Total(int a, int b, int c)
    {
        var product = ((a + b)) * c;
        return (product);
    }
}
```

```csharp after id=12-28
public class Sums
{
    public int Total(
        int a,
        int b,
        int c)
    {
        var product
            = (a + b)
            * c;

        return product;
    }
}
```

### Switch statement to switch expression (`switch_to_expression`)

csf rewrites a switch statement into a switch expression when every section is a single `return`, or every section assigns the same target and breaks.

```csharp before id=12-29
public class Ranks
{
    public int Rank(int n)
    {
        switch (n)
        {
            case 1: return 10;
            case 2: return 20;
            default: return 0;
        }
    }
}
```

```csharp after id=12-29
public class Ranks
{
    public int Rank(
        int n)
    {
        return n switch
        {
            1 => 10,
            2 => 20,
            _ => 0,
        };
    }
}
```

### Target-typed `default` (`target_typed_default`)

csf rewrites `default(T)` to `default` in a declaration whose declared type is exactly `T`.

```csharp before id=12-30
public class Defaults
{
    public int Zero()
    {
        int zero = default(int);
        return zero;
    }
}
```

```csharp after id=12-30
public class Defaults
{
    public int Zero()
    {
        int zero
            = default;

        return zero;
    }
}
```

### Target-typed `new` (`target_typed_new`)

csf rewrites `T x = new T(...)` to `T x = new(...)`, the initializer kept, when the created type is the declared type.

```csharp before id=12-31
using System.Collections.Generic;

public class Baskets
{
    public List<int> Make()
    {
        List<int> sizes = new List<int>();
        return sizes;
    }
}
```

```csharp after id=12-31
using System.Collections.Generic;

public class Baskets
{
    public List<int> Make()
    {
        List<int> sizes
            = new();

        return sizes;
    }
}
```

### Redundant `this.` (`this_qualifier_strip`)

csf drops a `this.` when the bare name binds to the same member, and keeps it where a parameter or local of the same name shadows the member.

```csharp before id=12-32
public class Mirror
{
    private int _value;

    public int Value(int _value)
    {
        return this._value + _value;
    }

    public int Twice()
    {
        return this._value * 2;
    }
}
```

```csharp after id=12-32
public class Mirror
{
    private int _value;

    public int Twice()
    {
        return _value * 2;
    }

    public int Value(
        int _value)
    {
        return this._value + _value;
    }
}
```

### Unused private member (`unused_private_member`)

This rule needs a loaded project. csf removes a private field the compiler reports as never used (CS0169), a private field assigned but never read (CS0414) when every assignment is in the declaring file with a side-effect-free right-hand side (the assignments go too), and a private method nothing in the compilation reaches. It keeps a member that carries any attribute, or whose type carries one for serialization; a constructor, a partial method, an explicit interface implementation, an `extern` method, an operator and the entry point; a member whose name appears in disabled `#if` text; and everything when the project did not load fully sound or targets several frameworks. A member a generated partial uses (`[ObservableProperty]`, `[GeneratedRegex]`) counts as used.

```csharp before id=12-33 workspace
namespace Orchard;

public class Harvest
{
    private readonly int _baskets = 3;
    private int _unusedCount;

    public int Weigh(int apples)
    {
        return Scale(apples) + _baskets;
    }

    private static int Scale(int apples)
    {
        return apples * 2;
    }

    private static int Discarded(int pears)
    {
        return pears;
    }
}
```

```csharp after id=12-33
namespace Orchard;

public class Harvest
{
    private readonly int _baskets
        = 3;

    public int Weigh(
        int apples)
    {
        return Scale(apples)
            + _baskets;
    }

    private static int Scale(
        int apples)
    {
        return apples * 2;
    }
}
```

### Unused `using` (`unused_using`)

csf removes a top-level `using` directive the compiler reports as unnecessary (CS8019). In a project that targets several frameworks, a using goes only when every framework's build does without it.

```csharp before id=12-34
using System;
using System.Text;

public class Stamps
{
    public DateTime Now()
    {
        return DateTime.UtcNow;
    }
}
```

```csharp after id=12-34
using System;

public class Stamps
{
    public DateTime Now()
    {
        return DateTime.UtcNow;
    }
}
```

### `var` and explicit types (`var_vs_explicit`)

csf writes `var` for a local whose declared type is the type of its initializer, and keeps an explicit type that widens the initializer's type to an interface, a base type, `object` or `dynamic`. A declaration whose right side is a target-typed `new()` keeps its type (the type is what `new()` needs).

```csharp before id=12-35
using System.Collections.Generic;

public class Views
{
    public int Count(List<int> items)
    {
        int count = items.Count;
        string label = count.ToString();
        IEnumerable<int> view = items;
        return label.Length;
    }
}
```

```csharp after id=12-35
using System.Collections.Generic;

public class Views
{
    public int Count(
        List<int> items)
    {
        var count
            = items.Count;

        var label
            = count.ToString();

        IEnumerable<int> view
            = items;

        return label.Length;
    }
}
```

## 13. Views (`.cshtml`)

csf formats Razor views and pages, `.cshtml`. It formats no `.razor` files yet. The C# in a view follows the sections above, with 2 spaces a level in place of 4; HTML has the rules below. A folder walk, `--staged`, `--since` and `--stdin` take views beside `.cs` files. A view needs no project: csf reads its own text alone, so of the rewrites (§ 12) those that need only the syntax run, and none that writes C# newer than the view's project may allow, such as `[1, 2]` for `{ 1, 2 }`.

Whitespace can be visible in a page, which it never is in C#. So one rule comes before all others: **where the page has whitespace it keeps whitespace, a space or a line break, and where it has none csf adds none**, with one exception, block elements (below). Whitespace in front of an expression on the page is output, as in front of a word; in front of a statement (`@if`, `@{`) it is not, and neither is the line break behind one's `}`. After laying a view out, csf reads the result back and compares the two pages, character by character and on every way through the C#: the same tags, attributes, words, expressions and comments, and a gap exactly where there was one. A construct that would come out different is left as it was written, and what is around it is laid out.

- csf refuses a view only when Razor itself reports an error in it, and says on which line.
- A view that is no HTML is text (a `robots.txt`, a text mail) or XML (a feed, a sitemap), and each of its line breaks and blank lines counts: they and the tags stay as they are written, and only the C# in it is formatted.
    - A view that sets a content type without `html` in it is text, whatever tags it holds: `text/plain`, `text/css`, `application/json`, and a table sent as `application/vnd.ms-excel` too. csf reads the type from a string in the view: `Response.ContentType = "text/csv"`, by way of `Context`, `ViewContext.HttpContext` or a local variable as well, inside an `@if`, as one side of a `? :`, as a constant of `MediaTypeNames`, or as the header `Content-Type` by its name. The `Headers` of something else than the response, such as those of a request the view sends, count as well: such a view is a text to csf, and its tags stay as they are written. The same view without a type is HTML to csf ([below](#what-a-view-does-not-say)).
    - HTML is what has a tag HTML knows. `<` and a letter are none yet: `<https://...>`, `<name@@host>`, `List<string>` and a line of `///` are text. A name of HTML, a custom element (with a hyphen) or a tag helper of ASP.NET Core counts with an attribute, a `/>` or an end tag; the bare start tag alone counts for names no text would hold for something to fill in, such as `<br>`, `<p>` and `<td>`, not for `<title>` or `<input>`. A view whose only tags are a team's own tag helpers without a hyphen is therefore text to csf.
    - XML is a view that starts with `<?xml`, whose first tag is the root of a known format (`rss`, `feed`, `urlset`, `sitemapindex`, `opml`, `kml`, `gpx`, `plist`), has a prefix (`<soap:Envelope>`) or an `xmlns` that is not XHTML's, which sets any `ContentType` with `xml` in it, or in which a `<link>` or `<source>` holds something.
- Kept byte for byte: every attribute value, `@:` lines, a string in a directive, the text of a comment, and the content of
    - `pre`, `textarea`, `script`, `style` and `iframe`;
    - an element whose own `style` sets `white-space` to anything but `normal` and `nowrap`, or holds C# where such a declaration may stand (`style="@Model.Style"`, not `style="width: @width"` or `style="@(isWide ? "width: 100%" : "")"`), elements in it included, whatever those say themselves; and one with `xml:space="preserve"`;
    - an `<option>` without a `value`: ASP.NET compares its text with the model's value character by character, to select it;
    - a `<title>` with a tag in it, which a browser shows as text;
    - an element with `contenteditable="plaintext-only"`, or `-webkit-user-modify` in its `style`: a browser shows its whitespace as it is;
    - a `table` whose own `style` says `display: inline`.

  It is kept as well where the start tag stands in a block of C# (`@:<pre>`) or in a string of it (`@Html.Raw("<pre>")`, `@Html.Raw("<div style='white-space: pre'>")`), or where no end tag follows.
- `{{ ... }}` in text is code to Vue, Angular, Handlebars and their like, and is kept whole like an expression, C# and tags in it included: csf breaks no line in it and changes no whitespace. A `{{` that nothing closes in the same element is text.
- A tag without its other half (`@:<div>`, a `<li>` whose end tag is left out) is a line of its own; what stands behind it is not indented under it.

### Lines and blank lines

- csf indents with 2 spaces a level, markup and C# alike, and lays out to 80 columns. A continuation line is one level in.
- One blank line stands before and after anything taller than one line: an element, an expression, a comment with what it stands above; and around every block of code. Nowhere else, whatever the view had: between two parts of one line each there is none, nor just inside a tag or a brace.
- None stands inside a sentence, a run of words with the elements and expressions beside it.
- What a blank line in front of the page's first output would add is output itself, so csf adds none there. A file whose last output has no whitespace behind it gets no newline at its end: a partial's last line break is part of the page it lands in.

```cshtml before id=13-11
User-agent: *


@foreach (var path in Model.Hidden) {
<text>Disallow: @path
</text>
}

Sitemap:   @Url.Page("/Sitemap")
```

```cshtml after id=13-11
User-agent: *


@foreach (var path in Model.Hidden)
{
  <text>Disallow: @path
</text>
}

Sitemap:   @Url.Page("/Sitemap")
```

```cshtml before id=13-1
<section>
    <h2>Seeds</h2>
    @if (Model.Open) {
        <p>We ship on Monday.</p>
    } else {
        <p>Closed until spring.</p>
    }


    <p>Questions? Write to us.</p>
</section>
```

```cshtml after id=13-1
<section>
  <h2>Seeds</h2>

  @if (Model.Open)
  {
    <p>We ship on Monday.</p>
  }
  else
  {
    <p>Closed until spring.</p>
  }

  <p>Questions? Write to us.</p>
</section>
```

### Tags and attributes

- A tag is laid out as a call: with no attribute or one it stays on its line while it fits in 80 columns, with two or more each attribute takes a line of its own, one level in, at any width. `>` and `/>` stand right behind the last attribute, on its line, without a space: `type="text"/>`, `disabled/>`, `<br/>`.
- An attribute is one part and never breaks, however long. C# between attributes is a part like any other. What is glued together is one part: `data-@key="1"`, `@(name)="1"`, `@a@b`, and the tag `<h@(level)>`.
- An element that has no content by its name (`<br>`, `<input>`, `<img>`) ends in `/>`, unless an end tag of that name stands in the view. A `/>` on any other element is left. Letter case is left as well, and so are quotes, but for one place.
- A value without quotes goes on up to the next whitespace, so right in front of a `/>` it gets double quotes: `<input value=a />` becomes `<input value="a"/>`, `<input value=@Model.Query>` becomes `<input value="@Model.Query"/>`. That holds for the last value of a tag, and for one that the attribute order puts there. The others stay as they are. `name=it's` gets its quotes too: a browser reads the same value, but a tag helper, which got `it` before, now gets the whole.
- **With C# in such a value the quotes may change the page, and are meant to.** Without them, a browser reads the `/` as the value when the C# writes nothing, and only the first word when it writes several. In quotes the value is what the C# writes, which is what the author meant. Where a value is `null` or `false`, ASP.NET Core leaves the attribute out (but for `data-*`), with quotes or without.
- A tag keeps its end as it is written, a space in front of `/>` or none, and no `/` is added, where a `/` or a quote could become part of a value:
    - the last value has no quotes, and quotes are not known to be safe: it holds a `"`, a comment or a statement, or C# that may write a quote, such as `Html.Raw`, `Json.Serialize`, a helper that gives markup, a localizer, or a name the view itself gives to one of these; or C# is a part of the attribute's name;
    - the slash is a part of the value already, as in `<a href=/seeds/>` and `<input value=a/>`. To a tag helper it is not, so quotes would change one or the other;
    - the last part is C# with a string that may end in a value without quotes: `@(isShort ? "maxlength=5" : "")`. What Razor encodes counts, since a quote in it is written as `&quot;`; `Html.Raw("class=\"a\"")` is closed;
    - another value without quotes may come to stand there. In `<input value=@Model.Query disabled />` it takes in `disabled` when `Model.Query` is empty; in `<input value=a title="@Model.Title" />` it is the last one when `Model.Title` is `null`. Quotes around that value are the way to a plain end.
- A tag with a value without quotes that holds C# keeps the order of its attributes, but for the last one, which has its quotes by then.

```cshtml before id=13-2
<form asp-action="Save" method="post">
    <label asp-for="Name">Name</label>
    <input asp-for="Name" class="field" type="text">
    <span asp-validation-for="Name"></span>
    <input type="checkbox" name="organic" @(Model.Locked ? "disabled" : "")>
    <button type="submit" class="primary">
        Save
    </button>
</form>
```

```cshtml after id=13-2
<form
  asp-action="Save"
  method="post">
  <label asp-for="Name">Name</label>

  <input
    asp-for="Name"
    class="field"
    type="text"/>

  <span asp-validation-for="Name"></span>

  <input
    type="checkbox"
    name="organic"
    @(Model.Locked ? "disabled" : "")/>

  <button
    class="primary"
    type="submit">
    Save
  </button>
</form>
```

```cshtml before id=13-13
<input class="field" value=@Model.Query>
<img alt="A seed" src=~/seed.png />
<input @(Model.Short ? "maxlength=5" : "") />
<input value=@Model.Query disabled />
```

```cshtml after id=13-13
<input
  class="field"
  value="@Model.Query"/>

<img
  alt="A seed"
  src="~/seed.png"/>

<input @(Model.Short ? "maxlength=5" : "") />

<input
  value=@Model.Query
  disabled />
```

```cshtml before id=13-3
<div>
    <select class="field" asp-for="Size">
        <option value="">Choose a size</option>
        <option value="s" selected>Small</option>
    </select>
    <textarea rows="3" name="notes">
 Water
    weekly</textarea>
</div>
```

```cshtml after id=13-3
<div>
  <select
    asp-for="Size"
    class="field">
    <option value="">Choose a size</option>

    <option
      selected
      value="s">Small</option>
  </select>

  <textarea
    name="notes"
    rows="3">
 Water
    weekly</textarea>
</div>
```

### Attribute order (`csf_rule_sort_attributes`)

- csf writes a tag's attributes in alphabetical order, whatever their letter case, as it does named arguments (§ 12). A tag is left in its order when C# or a comment stands between its attributes, when a name stands twice (the first wins), when a value without quotes holds C# and gets none, when one holds `Html.Raw`, which may write a quote and so end its value, when one of them is Vue's or Alpine's `v-bind` or `x-bind`, which stands for several (the later one wins), or when one value may change what another reads: it calls code, assigns or counts up, and there is C# in a second one. What a tag helper takes without an `@` counts as C# too, where it reads as a call.
- Attributes that fill one dictionary of a tag helper stay in the order they are written, in the place of their common name: the later one wins, and a link gets its query in that order. They are `asp-all-route-data` with `asp-route-*`, `params` with `param-*`, and any name beside others that start with it and a hyphen, such as `view-data`; HTML's own `data-*` is sorted.

```cshtml before id=13-4
<a title="All seeds" href="/seeds" class="more">All</a>
<a title="@Next()" href="@Next()" class="more">More</a>
```

```cshtml after id=13-4
<a
  class="more"
  href="/seeds"
  title="All seeds">All</a>

<a
  title="@Next()"
  href="@Next()"
  class="more">More</a>
```

```cshtml before id=13-10
<a class="more" asp-route-sort="name" asp-route-page="2" asp-page="/Seeds">More</a>
<tr id="row-@(++row)" class="@Colour(row)"></tr>
```

```cshtml after id=13-10
<a
  asp-page="/Seeds"
  asp-route-sort="name"
  asp-route-page="2"
  class="more">More</a>

<tr
  id="row-@(++row)"
  class="@Colour(row)"></tr>
```

```cshtml before id=13-5 csf_rule_sort_attributes=false
<a title="All seeds" href="/seeds">All</a>
```

```cshtml after id=13-5
<a
  title="All seeds"
  href="/seeds">All</a>
```

### Elements and text

- A block element (one the HTML standard displays as a block, a list item or a part of a table, such as `div`, `p`, `li` and `td`) opens when it holds another element or a block of code, or when it does not fit on its line: its content goes one level in and its end tag on a line of its own. This is the one place where csf adds whitespace. A browser displays none there, as long as the element is the block its name says and no style sheet puts something in line there, with `::before` or `::after` ([below](#what-a-view-does-not-say)). One that holds only text or one expression and fits stays on its line. One that is open stays open.
- An element that says itself that it is none gets no whitespace beside its tags: with `hidden` or `popover`, or a `style` that floats it, positions it or sets another `display`, or a `table` with `align="left"`, `align="right"` or C# in its `align`, which floats it too; nor does a `dialog`, which is not displayed until it is opened, or anything in an `svg` or a `math`.
- Every other element, a tag helper's own included, is taken to stand in a sentence, where a gap shows. It opens where there is whitespace inside its tags; content glued to a tag stays glued to it.
- Every element, comment and block of code starts a line of its own where there is whitespace in front of it.
- A run of text beside one simple element or expression is a pair and stays on one line while it fits; a simple element has at most one attribute and holds nothing, text or one expression. With three or more parts, each takes a line of its own. Text too long for its line goes on in the next one at a space.
- What is glued to a word stays glued (`<b>5</b>%`, `(@Model.Count)`).
- Between two characters of Chinese or Japanese a browser drops a line break and shows a space, so there each stays what it is. The same holds beside a `<wbr>` and a zero-width space, written as the character, as `&#8203;` or as `&ZeroWidthSpace;`, but not where the gap is also at the edge of a block of C#, a `<textarea>` or a `<select>`: there it may be lost.
- Vue drops a gap between two elements when there is a line break in it, and keeps a space. So in a view with a sign of Vue, which is a `{{ ... }}` in its text or an attribute that starts with `v-`, `:` or `@@`, two elements that stand in a sentence with a space between them stay on one line, comments between them included. What C# may write between them counts as an element, and a block such as `@foreach (var a in b) { <i>@a</i> }` that is on one line stays there. To Angular or Handlebars, which such a view may be written for as well, the page is the same either way.

```cshtml before id=13-14
<p>{{ isOpen ? 'Ring  twice.' : 'Closed' }}   {{ day }}</p>
<div v-if="isOpen"><a href="/shop">Shop</a> <a href="/seeds">Seeds</a> <p>Come in.</p></div>
<p>Snow<wbr> drop, @Model.Name, <b>in  a</b> pot of <i>clay</i></p>
```

```cshtml after id=13-14
<p>{{ isOpen ? 'Ring  twice.' : 'Closed' }} {{ day }}</p>

<div v-if="isOpen">
  <a href="/shop">Shop</a> <a href="/seeds">Seeds</a>
  <p>Come in.</p>
</div>

<p>
  Snow<wbr> drop,
  @Model.Name,
  <b>in a</b>
  pot of
  <i>clay</i>
</p>
```

```cshtml before id=13-6
<ul>
    <li>Tulip</li> <li>Crocus</li><li>Iris</li>
    <li>
        Free over <b>20</b>
    </li>
    <li><a href="/sale" class="hot">Sale</a></li>
</ul>
<p>Read <a href="/terms">the terms</a> and <a href="/privacy">the privacy note</a> before you pay.</p>
<p>Bulbs go out in the autumn, a week before the first frost is due where you live.</p>
```

```cshtml after id=13-6
<ul>
  <li>Tulip</li>
  <li>Crocus</li>
  <li>Iris</li>

  <li>
    Free over <b>20</b>
  </li>

  <li>
    <a
      class="hot"
      href="/sale">Sale</a>
  </li>
</ul>

<p>
  Read
  <a href="/terms">the terms</a>
  and
  <a href="/privacy">the privacy note</a>
  before you pay.
</p>

<p>
  Bulbs go out in the autumn, a week before the first frost is due where you
  live.
</p>
```

### Code

- Braces stand on their own line (§ 5), for `@section` and `@functions` too. `@{` is the exception: Razor wants that brace right behind the `@`.
- Markup in a block of code is a statement of it, one level in.
- An expression beside a word or in an attribute's value is written whole on its line, as in an interpolated string (§ 3). One that stands by itself is laid out as C#. Where its chain breaks (§ 4), csf puts it in `@( )`: without the brackets a line break ends the expression.
- `Model`, `Html`, `Url`, `ViewBag`, `ViewData`, `TempData` `Layout`, `Path` and the other members every view has are read as values, in a view with `@page` those of a page as well (`Request`, `ModelState`), and so is a name the view injects or declares in `@functions`.
- `@functions` is a type's body: its members are ordered (§ 7) and have a blank line between them (§ 8).

```cshtml before id=13-7
@{
    ViewData["Title"] = "Basket";
    var total = Model.Lines.Sum(l => l.Price);
}
<table>
    @foreach (var line in Model.Lines) {
        <tr>
            <td>@line.Name</td> <td>@line.Price</td>
        </tr>
    }
</table>
@await Html.PartialAsync("_Total", total)
@Model.Lines.Where(line => line.IsGift).Count()
@section Scripts {
    <script src="/basket.js"></script>
}
```

```cshtml after id=13-7
@{
  ViewData["Title"]
    = "Basket";

  var total
    = Model
      .Lines
      .Sum(l => l.Price);
}
<table>
  @foreach (var line in Model.Lines)
  {
    <tr>
      <td>@line.Name</td>
      <td>@line.Price</td>
    </tr>
  }
</table>

@await Html.PartialAsync(
  "_Total",
  total)

@(Model
  .Lines
  .Where(line => line.IsGift)
  .Count())

@section Scripts
{
  <script src="/basket.js"></script>
}
```

### Directives and comments

- Directives at the top of a view go in one order: `@page`, `@namespace`, `@attribute`, `@layout`, `@inherits`, `@implements`, `@typeparam`, `@using`, `@inject`, `@model`, then `@addTagHelper`, `@removeTagHelper` and `@tagHelperPrefix` in the order they were written, since each acts on the ones before it. `@using` is ordered as in § 12, `@inject` by its type. A run with a comment in it keeps its order, as does one that injects a name twice, where the last one counts; and a directive below the first markup keeps its place.
- One blank line stands between two kinds of directive when there is a blank line among or below them already: a first one would be output.
- A comment on a line of its own keeps one, at the indent of what follows; one at the end of a line stays there.

```cshtml before id=13-8
@model Basket
@using Orchard.Prices
@inject IClock Clock
@using Orchard

<p>
    @* the clock is UTC *@
    @Clock.Today
</p>
```

```cshtml after id=13-8
@using Orchard
@using Orchard.Prices

@inject IClock Clock

@model Basket

<p>
  @* the clock is UTC *@
  @Clock.Today
</p>
```

- `@* @csformat-skip *@` in front of the first markup leaves the view byte for byte (§ 15). `generated_code = true` in `.editorconfig` does the same.

```cshtml before id=13-12
<p style="white-space: pre-line">Ring twice.
Back door.</p>
<select asp-for="Size">
    <option> Small </option><option value="m">Medium</option>
</select>
<input value=@Model.Query type="search">
<div>Sold out<div hidden>until May</div></div>
```

```cshtml after id=13-12
<p style="white-space: pre-line">Ring twice.
Back door.</p>

<select asp-for="Size">
  <option> Small </option>
  <option value="m">Medium</option>
</select>

<input
  value=@Model.Query
  type="search">

<div>
  Sold out<div hidden>until May</div>
</div>
```

```cshtml before id=13-9
@* @csformat-skip: sent as mail *@
<table><tr><td>Hello</td></tr></table>
```

```cshtml after id=13-9
@* @csformat-skip: sent as mail *@
<table><tr><td>Hello</td></tr></table>
```

### What a view does not say

csf reads the view and nothing else: no style sheet, no script, no tag helper, no other view. Where one of those gives whitespace a meaning, csf cannot see it, and a page may be displayed differently after formatting. The way out is `@* @csformat-skip *@` at the top of the view or, where it is about `white-space`, a `style` on the element itself. These are the cases:

- **Style sheets and classes**, a `<style>` in the view included. A class, or a rule for a name, may set `white-space: pre-wrap`, and then the whitespace csf changes in that element is displayed. It may make a block element one that stands in a sentence (`display: inline-block` on `li`), and then the gap csf adds beside it shows; it may write something in line at the edge of a block with `::before` or `::after`, and then the gap csf adds inside its tags shows beside that; or it may select by `:empty`, which an element with a line break in it is not. A `style` that C# or a script sets later is one of these too.
- **Tag helpers whose content counts.** A tag helper may read its content line by line, as one for Markdown does, or compare it. Of ASP.NET Core's own only the one for `<option>` does. csf lays the content out as any other.
- **A tag helper under another name.** With `@tagHelperPrefix`, or a tag helper of a team's own that takes the place of an element of HTML, the name does not say what the page gets.
- **Scripts** that read `innerHTML`, `textContent` or `childNodes`, as an editor on a `contenteditable` element does, or the text of an `<option>` that has a `value`. A program that reads the text of an element is one as well: microdata (`itemprop`), a `<time>` without a `datetime`, a diagram or Markdown in a `<div>`.
- **Templates of a script.** `{{ ... }}` is known to csf, other delimiters (`{% %}`, `[[ ]]`, `${ }`) are not, nor is a Vue page without any of the signs above, or an expression in one that writes nothing between two elements, or a method of the view with markup in it on one line (`async Task Row() { <b>1</b> <i>2</i> }`): the gap behind its last element may be lost.
- **What kind of page it is.** A view of JavaScript, CSS, JSON or a calendar with something in it that looks like a tag of HTML is HTML to csf when it sets no content type, when the type comes from a variable, or when the page model, the controller or `_ViewStart` sets it. `Response.ContentType` in the view itself is the way to say it.
- **XML without a sign of it**: no declaration, no `xmlns`, a root csf does not know, and a name in it that HTML has too (`<books><title>`).
- **Rare values in a `style`**: `display: ruby` and `display: math`, and on a `table` `all` or a `display` from a `var(...)`.
- **C# that writes markup**: a value in a `style` that brings a second declaration (`width: @width` where `width` is `"1px; white-space: pre"`), a string from elsewhere that opens an element or ends in half an attribute, an `IHtmlContent` that writes a quote into a value in quotes, and Chinese text beside a gap, or a character of it written as a number (`&#26085;`).
- **Markup a browser has to mend**: text directly in a `<tr>`, which a browser puts in front of the table, a `<col>` outside a table, a `<title>` in the body, a `<p>` or `<div>` in a `<ruby>`, or elements that end in the wrong order. csf reads the tags as they are written.
- **C# among the attributes that writes a value without quotes**, out of sight: `<input @Model.Attributes />` becomes `<input @Model.Attributes/>`, and when that writes `maxlength=5`, a browser reads `5/`. An `IHtmlContent` from elsewhere that writes a quote, in a value that got its quotes from csf, is the same.
- **Where the page lands.** A partial that another view puts into a `<pre>`, into a string or into a text mail.

A view with `@helper`, from ASP.NET MVC 5 and before, is no view to the Razor of ASP.NET Core, which reports an error in it; so csf refuses it, and `--check` fails. Leave such views out with `generated_code = true` under a glob for them in the `.editorconfig` (`[Legacy/**.cshtml]`), or with `@* @csformat-skip *@` at the top of each.

## 14. `#if` / `#else` / `#endif`

- csf writes every preprocessor directive line (`#if`, `#else`, `#endif`, `#region`, `#endregion`, `#nullable`, `#pragma`) at column 0, as written, and keeps `#region` / `#endregion` and `#nullable` in place.
- A file that carries an `#error` or `#warning` directive is formatted like any other file; the directive stays as written at column 0.
- csf formats the code of every branch, the ones the build leaves off included. After the default configuration (no symbols defined) it formats the file once per symbol set that turns on a branch no earlier pass formatted, the smallest sets first, then in name order, then the default configuration again, repeating until a whole round changes nothing, so the output is a fixed point of every configuration.
- The passes for those sets lay the code out and apply the in-place rules only; the rules that move code (member reorder, the using, named-argument and switch-case sorts, local-function placement, the namespace form) and the semantic rules follow the default configuration alone.
- A branch no symbol set can turn on (`#if false`, `#if A && !A`) stays as written, and so does a branch under which the file does not parse or whose pass fails the round-trip check; a warning says so.
- A file that does not parse with no symbols defined, as when only the branches of an `#if` close a construct, is formatted under the symbol sets it does parse with.
- An `#if` branch can open a brace that the code behind `#endif` closes. When a rewrite would then leave another branch without its brace, csf changes the layout of that file only and says so in a warning.

```csharp before id=14-1
public class Settings
{
#if LEGACY
    public int Old() {return 1;}
#else
    public int Current() {return 2;}
#endif
}
```

```csharp after id=14-1
public class Settings
{
#if LEGACY
    public int Old()
    {
        return 1;
    }
#else
    public int Current()
    {
        return 2;
    }
#endif
}
```

```csharp before id=14-2
public class Shelf
{
    public void Fill(bool wide, bool high)
    {
#if WIDE
        if (wide)
        {
#else
        if (high)
        {
#endif
            Add(1);
            Add( 2 );
        }
    }
}
```

```csharp after id=14-2
public class Shelf
{
    public void Fill(
        bool wide,
        bool high)
    {
#if WIDE
        if (wide)
        {
#else
        if (high)
        {
#endif
            Add(1);

            Add(2);
        }
    }
}
```

## 15. Off-limits markers

- `// @csformat-skip` before a file's first token, among its header comments, leaves the file byte for byte, even when it does not parse; a note may follow the marker (`// @csformat-skip: vendored`). In a view it is `@* @csformat-skip *@`, in a project file `<!-- @csformat-skip -->` before the root element. The marker does not count below the first token, in a block comment or inside a branch that is off. The parameter reorder (§ 12) changes no signature such a file declares or reaches, so no other file changes for its sake.
- A generated file is left byte for byte in the same way: one `.editorconfig` marks with `generated_code = true`, or, when no such key applies, one whose name ends in `.designer.cs`, `.generated.cs`, `.g.cs` or `.g.i.cs` or starts with `TemporaryGeneratedFile_`, or that has `<auto-generated` or `<autogenerated` in a comment before its first token (case ignored). `generated_code = false` formats a file whatever its name or header says.
- A directory walk enters no `bin`, `obj` or `node_modules` folder, follows no symbolic link, skips the files git ignores (one `git check-ignore` per repository; a tracked file is never ignored; when git cannot answer, every file is taken and a warning says so), never enters `.git`, and formats each real file once however many paths reach it. It skips a git submodule, which is another repository with rules of its own; a walk that starts in the submodule takes its files. A clone the repository around it does not record as a submodule is walked, unless its folder is ignored. A file named on the command line is always taken.
- `// @csformat-skip-rule(...)` is not implemented; `.editorconfig` keys (`csf_rule_<id>`, `csf_reorder_members`, `csf_reorder_parameters`, § 12) switch rules off per directory instead.

```csharp before id=15-1
// @csformat-skip: vendored
namespace Vendored { public class Blob { int x; } }
```

```csharp after id=15-1
// @csformat-skip: vendored
namespace Vendored { public class Blob { int x; } }
```

```csharp before id=15-2
// <auto-generated/>
namespace Generated { public class Blob { int x; } }
```

```csharp after id=15-2
// <auto-generated/>
namespace Generated { public class Blob { int x; } }
```

## 16. Project files

csf formats MSBuild projects (`.csproj`, `.vbproj`, `.sqlproj`, `.proj`), files of properties and targets (`.props`, `.targets`) and `.slnx` solutions. A folder walk, `--staged`, `--since` and `--stdin` take them beside `.cs` files. It does not format `.sln`, `.fsproj` or `.config` files. A project file needs no project loaded: csf reads its own text alone.

A project file is a program: what MSBuild makes of it hangs on the order of its elements and on every character of its values. So csf changes the whitespace between tags and inside a tag, the order of references in a plain group, and nothing else. Before it writes a file, csf reads the bytes it is about to write with .NET's own XML reader and compares them with the file: the same elements, attributes, values, comments and instructions in the same order, UTF-8 with a byte-order mark, the file's own line endings, one newline at the end. A file that fails is refused and stays as it is.

### Lines and tags

- csf indents with 2 spaces a level and starts each element on a line of its own.
- The attributes of a tag stay on its line, however long it gets: project files have no line limit. A tag written over several lines is joined. One space stands between two attributes, none around `=`, and none before `/>`.
- Attributes keep their order, their values and their quotes, character for character. A value with a line break in it keeps that, so its tag stays on several lines.
- Exactly one blank line stands between two neighbours that are a `PropertyGroup`, an `ItemGroup`, an `ItemDefinitionGroup`, an `ImportGroup`, a `Choose` or a `Target`. Anywhere else a blank line stays where there was one, and a run of them becomes one. None stands just inside a tag.
- `<Foo></Foo>` stays as it is and does not become `<Foo/>`.

```csproj before id=16-1
<Project Sdk="Microsoft.NET.Sdk">

    <PropertyGroup>
        <TargetFramework>net11.0</TargetFramework>


        <RootNamespace>Orchard</RootNamespace>
    </PropertyGroup>
    <ItemGroup>
        <PackageReference Include="Orchard.Analyzers"
                          Version="1.0.0"
                          PrivateAssets="all"
                          IncludeAssets="runtime; build; native; contentfiles; analyzers" />
        <Compile Remove="Old\**" /><Compile Include="New\**" />
    </ItemGroup>

</Project>
```

```csproj after id=16-1
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>net11.0</TargetFramework>

    <RootNamespace>Orchard</RootNamespace>
  </PropertyGroup>

  <ItemGroup>
    <PackageReference Include="Orchard.Analyzers" Version="1.0.0" PrivateAssets="all" IncludeAssets="runtime; build; native; contentfiles; analyzers"/>
    <Compile Remove="Old\**"/>
    <Compile Include="New\**"/>
  </ItemGroup>
</Project>
```

### Values and comments

- What stands between the tags of a property or of an item's metadata is its value, and is kept with every space and line break in it. So is the code of an inline task, `ProjectExtensions`, an element csf does not know, one that holds text beside its elements, and one with `xml:space`.
- A comment is kept as written, the lines inside it too. On a line of its own it is indented as the element it stands in front of, with no blank line put between the two; behind something on the same line it stays there.

```props before id=16-2
<Project>
    <PropertyGroup> <!-- shown on the web page -->
        <Description>
          Seeds,
            and labels for them.
        </Description><Authors>The gardeners</Authors> <!-- all of them -->
    </PropertyGroup>
    <!-- Only when packing:
           see the notes. -->
    <PropertyGroup Condition="'$(Pack)' == 'true'"><Blank> </Blank></PropertyGroup>
</Project>
```

```props after id=16-2
<Project>
  <PropertyGroup> <!-- shown on the web page -->
    <Description>
          Seeds,
            and labels for them.
        </Description>
    <Authors>The gardeners</Authors> <!-- all of them -->
  </PropertyGroup>

  <!-- Only when packing:
           see the notes. -->
  <PropertyGroup Condition="'$(Pack)' == 'true'">
    <Blank> </Blank>
  </PropertyGroup>
</Project>
```

### Order of references (`csf_rule_sort_references`)

csf sorts the `PackageReference`, `ProjectReference` or `PackageVersion` items of a group by `Include`, upper and lower case and the two slashes alike. A blank line in a group is a border: what is above it and what is below it are sorted apart.

It sorts only where the order cannot count, and leaves every other group in its order. The group is an `ItemGroup` of the project itself, not of a `Choose` or a `Target`; it holds items of one of the three kinds and nothing else; there is no comment, no `Condition`, `Update`, `Remove` or `Exclude` in it, on the group or on an item; and each item includes one name written out, without `$(...)`, `@(...)`, a wildcard or a list, that no other item of the group has. Nothing else in a project file is sorted: not properties, imports, targets, other items or attributes, and nothing in a `.slnx`.

```csproj before id=16-3
<Project Sdk="Microsoft.NET.Sdk">
  <ItemGroup>
    <PackageReference Include="Orchard.Water"/>
    <PackageReference Include="orchard.seeds"/>

    <PackageReference Include="Tools.Test"/>
    <PackageReference Include="Tools.Bench"/>
  </ItemGroup>

  <ItemGroup>
    <!-- first, for its build targets -->
    <PackageReference Include="Orchard.Tools"/>
    <PackageReference Include="Orchard.Labels"/>
  </ItemGroup>
</Project>
```

```csproj after id=16-3
<Project Sdk="Microsoft.NET.Sdk">
  <ItemGroup>
    <PackageReference Include="orchard.seeds"/>
    <PackageReference Include="Orchard.Water"/>

    <PackageReference Include="Tools.Bench"/>
    <PackageReference Include="Tools.Test"/>
  </ItemGroup>

  <ItemGroup>
    <!-- first, for its build targets -->
    <PackageReference Include="Orchard.Tools"/>
    <PackageReference Include="Orchard.Labels"/>
  </ItemGroup>
</Project>
```

```csproj before id=16-4 csf_rule_sort_references=false
<Project Sdk="Microsoft.NET.Sdk">
  <ItemGroup>
    <ProjectReference Include="..\Seeds\Seeds.csproj" />
    <ProjectReference Include="..\Labels\Labels.csproj" />
  </ItemGroup>
</Project>
```

```csproj after id=16-4
<Project Sdk="Microsoft.NET.Sdk">
  <ItemGroup>
    <ProjectReference Include="..\Seeds\Seeds.csproj"/>
    <ProjectReference Include="..\Labels\Labels.csproj"/>
  </ItemGroup>
</Project>
```

### What csf leaves alone

- `<!-- @csformat-skip -->` before the root element leaves the file byte for byte, and so does `generated_code = true`, or `<auto-generated` in a comment before the root element (§ 15).
- csf leaves a file unchanged, with a warning, that is not XML (a `.props` or `.targets` of another tool), whose root element is not `Project` or `Solution`, that has a document type, that declares an encoding other than UTF-8, or that nests more than 200 levels deep.
- XML that is not well-formed is an error, with its line.
