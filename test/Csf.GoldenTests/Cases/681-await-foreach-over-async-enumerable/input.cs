using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

class Stream
{
    public async IAsyncEnumerable<int> Numbers(int count, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken token = default)
    {
        for (int i = 0; i < count; i++) { await Task.Delay(1, token); yield return i; }
    }

    public async Task<int> Sum(IAsyncEnumerable<int> numbers, CancellationToken token)
    {
        int total=0;
        await foreach (var n in numbers.WithCancellation(token).ConfigureAwait(false)) { total += n; }
        await foreach (int n in Numbers(3)) total += n;
        return total;
    }
}
