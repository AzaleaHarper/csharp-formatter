using System.Text;
using Xunit;

namespace Csf.Cli.Tests;

/// <summary>
/// The layout keys an <c>.editorconfig</c> often carries, through the csf binary. The layout
/// is fixed, so <c>indent_size</c>, <c>indent_style</c> and <c>insert_final_newline</c>
/// change nothing: a file is written with four spaces a level, no tabs and exactly one
/// newline at the end, whatever they say.
/// </summary>
public sealed class FixedLayoutKeysProcessTests
    : IDisposable
{
    private const string EveryKey
        = "indent_size = 2\nindent_style = tab\ninsert_final_newline = false";

    // Written with tabs, with two spaces and with sixteen, and with no newline at the end.
    private const string Scales
        = "namespace Orchard;\n\npublic class Scales\n{\n\tpublic int Twice(int weight)\n\t{\n  if (weight > 0)\n  {\n                return weight * 2;\n  }\n\n\treturn 0;\n\t}\n}";

    private readonly string _root
        = Directory.CreateTempSubdirectory("csf-fixed-layout-")
            .FullName;

    public FixedLayoutKeysProcessTests()
    {
        Directory.CreateDirectory(RuntimeDirectory);

        Directory.CreateDirectory(Work);
    }

    private string RuntimeDirectory
        => Path.Combine(
            _root,
            "runtime");

    private string ScalesPath
        => Path.Combine(
            Work,
            "Scales.cs");

    private string Work
        => Path.Combine(
            _root,
            "work");

    [Theory]
    [InlineData("indent_size = 2")]
    [InlineData("indent_style = tab")]
    [InlineData("insert_final_newline = false")]
    [InlineData(EveryKey)]
    public async Task A_File_In_Csfs_Layout_Passes_The_Check_Whatever_The_Keys_Say(
        string keys)
    {
        await FormattedAsync();

        WriteKeys(keys);

        var check
            = await CsfProcess.RunAsync(
                Work,
                [
                    "--no-daemon",
                    "--check",
                    ".",
                ],
                RuntimeDirectory);

        Assert.True(
            check.ExitCode == 0,
            check.ToString());
    }

    [Theory]
    [InlineData("indent_size = 2")]
    [InlineData("indent_style = tab")]
    [InlineData("insert_final_newline = false")]
    [InlineData(EveryKey)]
    public async Task A_Layout_Key_Changes_Nothing(
        string keys)
    {
        var withoutTheKeys
            = await FormattedAsync();

        WriteKeys(keys);

        Assert.Equal(
            withoutTheKeys,
            await FormattedAsync());
    }

    public void Dispose()
        => Directory.Delete(
            _root,
            recursive: true);

    [Fact]
    public async Task Under_Every_Key_A_File_Has_Four_Spaces_A_Level_No_Tabs_And_One_Newline_At_The_End()
    {
        WriteKeys(EveryKey);

        var text
            = Encoding.UTF8
                .GetString(await FormattedAsync());

        Assert.DoesNotContain(
            "\t",
            text);

        Assert.Contains(
            "            return weight * 2;",
            text.Split('\n'));

        Assert.EndsWith(
            "}\n",
            text);
    }

    private void WriteKeys(
        string keys)
        => File.WriteAllText(
            Path.Combine(
                Work,
                ".editorconfig"),
            $"root = true\n\n[*.cs]\n{keys}\n");

    // Writes the file as the constant has it, formats the folder and returns the file's bytes.
    private async Task<byte[]> FormattedAsync()
    {
        await File.WriteAllTextAsync(
            ScalesPath,
            Scales);

        var run
            = await CsfProcess.RunAsync(
                Work,
                [
                    "--no-daemon",
                    ".",
                ],
                RuntimeDirectory);

        Assert.True(
            run.ExitCode == 0,
            run.ToString());

        return await File.ReadAllBytesAsync(ScalesPath);
    }
}
