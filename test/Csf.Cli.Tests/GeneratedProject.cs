using System.Text;

namespace Csf.Cli.Tests;

/// <summary>
/// A project file made by chance out of what one can hold: groups, targets and choices, items
/// of every kind, comments, instructions, CDATA and text in any place, and any white space.
/// </summary>
internal sealed class GeneratedProject
{
    private static readonly string[] Blanks
        =
        [
            "",
            "",
            " ",
            "\n",
            "\n",
            "\n    ",
            "\n\n",
            " \n \n\n\t",
        ];

    private static readonly string[] Containers
        =
        [
            "PropertyGroup",
            "ItemGroup",
            "ItemGroup",
            "ItemGroup",
            "ItemDefinitionGroup",
            "ImportGroup",
            "Choose",
            "When",
            "Target",
            "UsingTask",
            "ProjectExtensions",
            "Unknown",
        ];

    private static readonly string[] Items
        =
        [
            "PackageReference",
            "ProjectReference",
            "PackageVersion",
            "Compile",
        ];

    private static readonly string[] Names
        =
        [
            "A",
            "a",
            "B",
            "b.c",
            "..\\d",
            "../D",
            "$(E)",
            "f;g",
            "h*",
            "&amp;",
            "i\n j",
        ];

    private static readonly string[] Texts
        =
        [
            "",
            " ",
            "x",
            " x\n  y ",
            "$(A)",
            "&lt;",
            "<![CDATA[ <z> ]]>",
            "<Inner  a='1' />",
        ];

    private readonly Random _random;

    private readonly StringBuilder _text
        = new();

    private GeneratedProject(
        int seed)
        => _random
            = new Random(seed);

    public static string Of(
        int seed)
    {
        GeneratedProject project
            = new(seed);

        if (project.OneIn(4))
        {
            project
                ._text
                .Append("<?xml version=\"1.0\" encoding=\"utf-8\"?>");
        }

        project.Between();

        project.Element(
            "Project",
            depth: 0);

        project.Between();

        return project
            ._text
            .ToString();
    }

    private void Element(
        string name,
        int depth)
    {
        _text
            .Append('<')
            .Append(name);

        foreach (var attribute in new[]
            {
                "Include",
                "Condition",
                "Version",
                "Update",
                "xml:space",
            })
        {
            if (attribute == "Include"
                ? Items.Contains(name)
                    && !OneIn(12)
                : OneIn(
                    attribute == "Version"
                        ? 3
                        : 14))
            {
                var quote
                    = OneIn(5)
                    ? '\''
                    : '"';

                _text
                    .Append(
                        Pick(
                            [
                                " ",
                                " ",
                                "  ",
                                "\n     ",
                            ]))
                    .Append(attribute)
                    .Append(
                        Pick(
                            [
                                "=",
                                "=",
                                " = ",
                            ]))
                    .Append(quote)
                    .Append(
                        attribute == "xml:space"
                            ? "preserve"
                            : Pick(Names))
                    .Append(quote);
            }
        }

        _text.Append(
            Pick(
                [
                    "",
                    "",
                    " ",
                    "\n",
                ]));

        if (OneIn(5)
            && depth > 0)
        {
            _text.Append("/>");

            return;
        }

        _text.Append('>');

        if (Items.Contains(name)
            || depth > 4)
        {
            if (OneIn(3))
            {
                Between();

                _text
                    .Append("<Meta>")
                    .Append(
                        Pick(Texts))
                    .Append("</Meta>");
            }
            else if (OneIn(3))
            {
                _text.Append(
                    Pick(Texts));
            }

            Between();
        }
        else
        {
            var count
                = _random.Next(5);

            var item
                = Pick(Items);

            for (var index = 0;
                 index < count;
                 index++)
            {
                Between();

                if (name is "ItemGroup")
                {
                    Element(
                        OneIn(6)
                            ? Pick(Items)
                            : item,
                        depth + 1);
                }
                else if (name is "PropertyGroup")
                {
                    _text
                        .Append("<P>")
                        .Append(
                            Pick(Texts))
                        .Append("</P>");
                }
                else
                {
                    Element(
                        Pick(Containers),
                        depth + 1);
                }
            }

            Between();

            if (OneIn(25))
            {
                _text.Append("text");
            }
        }

        _text
            .Append("</")
            .Append(name)
            .Append(
                OneIn(9)
                    ? " "
                    : "")
            .Append('>');
    }

    private void Between()
    {
        _text.Append(
            Pick(Blanks));

        while (OneIn(7))
        {
            _text
                .Append(
                    Pick(
                        [
                            "<!-- c -->",
                            "<!-- c \n    d -->",
                            "<!---->",
                            "<?i j?>",
                        ]))
                .Append(
                    Pick(Blanks));
        }
    }

    private T Pick<T>(
        T[] values)
        => values[
            _random.Next(values.Length)];

    private bool OneIn(
        int count)
        => _random.Next(count)
        == 0;
}
