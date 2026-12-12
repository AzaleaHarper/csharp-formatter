namespace N;

using System;
using System.Threading;
using System.Threading.Tasks;

public class C
{
    private static async Task<int> FormatOnceAsync(
        string absolutePath,
        Func<string, bool, string?, CancellationToken, Task<int>>
            formatDelegate)
        => await formatDelegate(
            absolutePath,
            /* checkOnly: */ false,
            /* workspaceHint: */ null,
            CancellationToken.None);
}
