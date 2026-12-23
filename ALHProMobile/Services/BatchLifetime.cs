using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace ALHProMobile.Services;

// Owned by the background operation. A page can disappear without closing the scope.
internal sealed class BatchLifetime(IDisposable scope)
{
    private int started;
    internal async Task<T> RunAsync<T>(Func<Task<T>> work)
    {
        if (Interlocked.Exchange(ref started, 1) != 0) throw new InvalidOperationException("批次已经启动");
        try { return await Task.Run(work).ConfigureAwait(false); }
        finally { scope.Dispose(); }
    }

    internal static async Task CopyAsync(Stream input, Stream output, CancellationToken ct, Action<int> wrote,
        Action<CancellationToken>? wait = null)
    {
        byte[] buffer = new byte[81920];
        while (true)
        {
            ct.ThrowIfCancellationRequested();
            wait?.Invoke(ct);
            int count = await input.ReadAsync(buffer, 0, buffer.Length, ct).ConfigureAwait(false);
            if (count == 0) break;
            await output.WriteAsync(buffer, 0, count, ct).ConfigureAwait(false);
            wrote(count);
        }
        await output.FlushAsync(ct).ConfigureAwait(false);
        ct.ThrowIfCancellationRequested();
    }
}
