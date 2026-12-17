// A link whose receiver is a type or a namespace stays on the receiver's line (spec § 4):
// a type-qualified head is one name, and a chain breaks from its first value receiver on.
using System;
using System.Text;
using System.Threading.Tasks;

namespace Heads;

public class Ids
{
    public async Task Make(
        string name,
        string[] items)
    {
        var created
            = Factory.Create(
                1,
                2);

        var k
            = string.Format(
                "{0}",
                name);

        await Task.Delay(
            1);

        Console.WriteLine(
            name);

        System.Console.WriteLine(
            name);

        var id
            = Guid.NewGuid()
                .ToString();

        var text
            = new Text.StringBuilder()
                .Append(
                    name)
                .ToString();

        Console.Out
            .WriteLine(
                name);

        var result
            = await Task.FromResult(
                name
                    .ToUpperInvariant());

        var joined
            = string.Join(
                ",",
                items)
                .Trim();

        var bytes
            = Encoding.UTF8
                .GetBytes(
                    name);

        var locale
            = Locale.EnGb;

        var empty
            = string.Empty;

        var count
            = Factory.Create(
                1,
                2)
                .Items
                .Count;
    }
}
