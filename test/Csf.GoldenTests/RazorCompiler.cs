using System.Collections;
using System.Reflection;
using System.Runtime.Loader;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.GoldenTests;

/// <summary>
/// Microsoft's Razor compiler, the one of the .NET SDK that builds these tests: it turns a view
/// into C#, and two views whose C# outputs the same are the same page. csf's own check reads a
/// view with a copied parser; this one owes csf nothing.
/// </summary>
/// <remarks>
/// It is loaded beside csf, with the Roslyn it was built for, and reached by reflection: its
/// names are those of the parser csf holds a copy of.
/// </remarks>
internal static partial class RazorCompiler
{
    private const string BlockTag
        = """</?(?:address|article|aside|blockquote|body|caption|center|col|colgroup|dd|details|dir|div|dl|dt|fieldset|figcaption|figure|footer|form|h[1-6]|head|header|hgroup|hr|html|legend|li|main|menu|nav|ol|optgroup|option|p|section|summary|table|tbody|td|tfoot|th|thead|title|tr|ul)(?=[\s>/⟦|])(?:⟦[^⟧]*⟧|[^>⟦])*>""";

    private const BindingFlags Members
        = BindingFlags.Instance
        | BindingFlags.NonPublic
        | BindingFlags.Public
        | BindingFlags.Static;

    private static readonly Lazy<Func<string, string>> Generate
        = new(Load);

    /// <summary>The C# the compiler makes of a view.</summary>
    public static string Compile(
        string view)
        => Generate.Value(view);

    /// <summary>
    /// What the compiled view outputs, and the C# it runs in between: a run of whitespace is
    /// one space, whitespace beside a statement counts once, and whitespace beside the tag of a
    /// block element, which no browser displays, not at all.
    /// </summary>
    public static string Output(
        string view)
    {
        var body
            = CSharpSyntaxTree.ParseText(
                Generate.Value(view))
                .GetRoot()
                .DescendantNodes()
                .OfType<MethodDeclarationSyntax>()
                .Single(
                    static method => method
                        .Identifier
                        .Text
                        == "ExecuteAsync")
                .Body!;

        var output
            = SpacesRegex()
                .Replace(
                    VoidEndRegex()
                        .Replace(
                            Written(body),
                            ">"),
                    " ");

        output
            = StatementsRegex()
                .Replace(
                    output,
                    static run => Around(
                        run.Value,
                        WhitespaceInStatementsRegex()
                            .IsMatch(
                                StatementRegex()
                                    .Replace(
                                        run.Value,
                                        "\u0005"))));

        // Whitespace inside or beside a block's tag, statements between the two or not.
        output
            = BesideBlockRegex()
                .Replace(
                    output,
                    "$1");

        output
            = BeforeBlockRegex()
                .Replace(
                    output,
                    "$1");

        return BehindBlockRegex()
            .Replace(
                output,
                "$1")
            .Trim();
    }

    private static string Around(
        string statements,
        bool isSpaced)
    {
        var joined
            = StatementEdgeRegex()
                .Replace(
                    statements,
                    "|");

        return isSpaced
            ? $" {joined} "
            : joined;
    }

    // The literal text as it is, a written value as ⟦tokens⟧, any other token between \u0001 and \u0002.
    private static string Written(
        BlockSyntax body)
    {
        StringBuilder output
            = new();

        var tokens
            = body
                .DescendantTokens()
                .ToList();

        for (var index = 0;
             index < tokens.Count;
             index++)
        {
            var call
                = tokens[index].Parent?.Parent as InvocationExpressionSyntax;

            if (call?.Expression != tokens[index].Parent
                || tokens[index].Text is not ("BeginWriteAttribute"
                    or "EndWriteAttribute"
                    or "Write"
                    or "WriteAttributeValue"
                    or "WriteLiteral"))
            {
                output
                    .Append('\u0001')
                    .Append(tokens[index].Text)
                    .Append('\u0002');

                continue;
            }

            if (tokens[index].Text == "BeginWriteAttribute")
            {
                output.Append(' ');
            }

            foreach (var argument in call!
                .ArgumentList
                .Arguments)
            {
                output.Append(
                    argument.Expression is LiteralExpressionSyntax
                    {
                        Token.Value: var value,
                    }
                        && tokens[index].Text != "Write"
                        ? value as string
                        : $"⟦{string.Join(' ', argument.DescendantTokens().Select(static token => token.Text))}⟧");
            }

            // On to the call's semicolon.
            while (!tokens[index].IsKind(SyntaxKind.SemicolonToken)
                || tokens[index].Parent != call.Parent)
            {
                index++;
            }
        }

        return output.ToString();
    }

    private static Func<string, string> Load()
    {
        var sdk
            = typeof(RazorCompiler)
                .Assembly
                .GetCustomAttributes<AssemblyMetadataAttribute>()
                .Single(
                    static attribute => attribute.Key == "SdksPath")
                .Value!;

        string[] folders
            =
            [
                Path.Combine(
                    sdk,
                    "Microsoft.NET.Sdk.Razor",
                    "source-generators"),
                Path.Combine(
                    sdk,
                    "..",
                    "Roslyn",
                    "bincore"),
            ];

        AssemblyLoadContext context
            = new("razor compiler");

        context.Resolving
            += (_,
                name) => folders
                    .Select(
                        folder => Path.GetFullPath(
                            Path.Combine(
                                folder,
                                $"{name.Name}.dll")))
                    .Where(File.Exists)
                    .Select(context.LoadFromAssemblyPath)
                    .FirstOrDefault();

        // Roslyn first: this process has its own, which the default context would answer with.
        foreach (var name in new[]
            {
                "Microsoft.CodeAnalysis.dll",
                "Microsoft.CodeAnalysis.CSharp.dll",
            })
        {
            context.LoadFromAssemblyPath(
                Path.GetFullPath(
                    Path.Combine(
                        folders[1],
                        name)));
        }

        var compiler
            = context.LoadFromAssemblyPath(
                Path.GetFullPath(
                    Path.Combine(
                        folders[0],
                        "Microsoft.CodeAnalysis.Razor.Compiler.dll")));

        const string Language
            = "Microsoft.AspNetCore.Razor.Language.";

        Type Named(
            string name)
            => compiler.GetType(
                name,
                throwOnError: true)!;

        var register
            = Named("Microsoft.AspNetCore.Mvc.Razor.Extensions.RazorExtensions")
                .GetMethod(
                    "Register",
                    Members)!;

        var builder
            = Named($"{Language}RazorProjectEngineBuilder");

        var create
            = Named($"{Language}RazorProjectEngine")
                .GetMethods(Members)
                .Single(
                    static method => method.Name == "Create"
                        && method
                            .GetParameters()
                            .Length
                            == 3);

        var setParserOptions
            = Named($"{Language}RazorProjectEngineBuilderExtensions")
                .GetMethod(
                    "ConfigureParserOptions",
                    Members)!;

        var setTokenizer
            = typeof(RazorCompiler)
                .GetMethod(
                    nameof(UseRoslynTokenizer),
                    Members)!
                .MakeGenericMethod(
                    Named($"{Language}RazorParserOptions+Builder"))
                .CreateDelegate(
                    setParserOptions
                        .GetParameters()[1]
                        .ParameterType);

        var configure
            = typeof(RazorCompiler)
                .GetMethod(
                    nameof(Configure),
                    Members)!
                .MakeGenericMethod(builder)
                .Invoke(
                    null,
                    [
                        register,
                        setParserOptions,
                        setTokenizer,
                    ]);

        var engine
            = create.Invoke(
                null,
                [
                    Named($"{Language}RazorConfiguration")
                        .GetField(
                            "Default",
                            Members)!
                        .GetValue(null),
                    Named($"{Language}RazorProjectFileSystem")
                        .GetMethod(
                            "Create",
                            Members,
                            [
                                typeof(string),
                            ])!
                        .Invoke(
                            null,
                            [
                                Path.GetTempPath(),
                            ]),
                    configure,
                ])!;

        var source
            = Named($"{Language}RazorSourceDocument")
                .GetMethods(Members)
                .Single(
                    static method => method.Name == "Create"
                        && method.GetParameters() is
                        [

                            {
                                ParameterType.Name: "String",
                            },

                            {
                                ParameterType.Name: "String",
                            },
                        ]);

        var process
            = engine
                .GetType()
                .GetMethods(Members)
                .Single(
                    static method => method.Name == "Process"
                        && method.GetParameters() is
                        [

                            {
                                ParameterType.Name: "RazorSourceDocument",
                            },
                            _,
                            _,
                            _,
                            _,
                        ]);

        return view =>
        {
            var parameters
                = process.GetParameters();

            var document
                = process.Invoke(
                    engine,
                    [
                        source.Invoke(
                            null,
                            [
                                view,
                                Path.Combine(
                                    Path.GetTempPath(),
                                    "View.cshtml"),
                            ]),
                        Enum.Parse(
                            parameters[1].ParameterType,
                            "Legacy"),
                        parameters[2]
                            .ParameterType
                            .GetField(
                                "Empty",
                                Members)!
                            .GetValue(null),
                        null,
                        CancellationToken.None,
                    ])!;

            var code
                = document
                    .GetType()
                    .GetField(
                        "_csharpDocument",
                        Members)!
                    .GetValue(document)!;

            var errors
                = ((IEnumerable)code
                    .GetType()
                    .GetProperty(
                        "Diagnostics",
                        Members)!
                    .GetValue(code)!)
                    .Cast<object>()
                    .Select(static diagnostic => diagnostic.ToString())
                    .ToList();

            return errors.Count == 0
                ? code
                    .GetType()
                    .GetProperty(
                        "Text",
                        Members)!
                    .GetValue(code)!
                    .ToString()!
                : throw new InvalidOperationException(
                    string.Join(
                        '\n',
                        errors));
        };
    }

    private static Action<TBuilder> Configure<TBuilder>(
        MethodInfo register,
        MethodInfo setParserOptions,
        Delegate setTokenizer)
        => builder =>
        {
            register.Invoke(
                null,
                [
                    builder,
                ]);

            setParserOptions.Invoke(
                null,
                [
                    builder,
                    setTokenizer,
                ]);
        };

    // As the SDK does for a project: raw strings, and all else of today's C#.
    private static void UseRoslynTokenizer<TOptions>(
        TOptions options)
        => typeof(TOptions)
            .GetProperty(
                "UseRoslynTokenizer",
                Members)!
            .SetValue(
                options,
                true);

    [GeneratedRegex(
        $@"\s+(\|(?:[^|⟦⟧<]*\|)*)(?={BlockTag})",
        RegexOptions.IgnoreCase)]
    private static partial Regex BeforeBlockRegex();

    [GeneratedRegex(
        $@"({BlockTag}\|(?:[^|⟦⟧<]*\|)*)\s+",
        RegexOptions.IgnoreCase)]
    private static partial Regex BehindBlockRegex();

    [GeneratedRegex(
        $@"\s*({BlockTag})\s*",
        RegexOptions.IgnoreCase)]
    private static partial Regex BesideBlockRegex();

    [GeneratedRegex(@"\s+")]
    private static partial Regex SpacesRegex();

    [GeneratedRegex(@"\u0002 ?\u0001|\u0002 ?$|^ ?\u0001")]
    private static partial Regex StatementEdgeRegex();

    [GeneratedRegex(@"\u0001[^\u0002]*\u0002")]
    private static partial Regex StatementRegex();

    [GeneratedRegex(@"(?: ?\u0001[^\u0002]*\u0002 ?)+")]
    private static partial Regex StatementsRegex();

    [GeneratedRegex(@"\s*/>")]
    private static partial Regex VoidEndRegex();

    [GeneratedRegex(@"^ | $|\u0005 \u0005")]
    private static partial Regex WhitespaceInStatementsRegex();
}
