// The catalogue of the house.
using System; // the base types
using System.Collections.Generic; /* lists and sets */
using System.IO; // files of the catalogue
using static System.Math; // Max and Min
using Text = System.Text; // one alias

namespace Library; // every shelf of the house

using System.Linq; // only inside this namespace

public class Catalogue
{
    private readonly List<string> _titles
        = new();

    public int Longest()
    {
        return Max(
            _titles
                .Select(title => title.Length)
                .DefaultIfEmpty()
                .Max(),
            0);
    }

    public string Read(
        string path)
    {
        Text.StringBuilder text
            = new();

        text.Append(
            File.ReadAllText(path));

        return text.ToString();
    }

    public void Report()
    {
        Console.WriteLine(_titles.Count);
    }
}
