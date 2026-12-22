using System.Collections.Concurrent;
using System.Runtime.ExceptionServices;

namespace ALHProMobile.Services;

// One writer per handoff. The producer transfers ownership on yield. Transform
// borrows each input until MoveNext and transfers each output even on failure.
internal static class BoundedFlow
{
    internal static void Run<T, U>(Func<CancellationToken, IEnumerable<T>> source,
        Action<IEnumerable<T>, Action<U>, CancellationToken> transform,
        Action<U, CancellationToken> sink, bool parallel, CancellationToken cancel)
        where T : class, IDisposable where U : class, IDisposable
    {
        static IEnumerable<T> Borrow(IEnumerable<T> input)
        {
            foreach (var item in input)
                using (item) yield return item;
        }
        if (!parallel)
        {
            transform(Borrow(source(cancel)), item => { using (item) sink(item, cancel); }, cancel);
            cancel.ThrowIfCancellationRequested();
            return;
        }
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        using var decoded = new BlockingCollection<T>(1);
        using var ready = new BlockingCollection<U>(1);
        ExceptionDispatchInfo? failure = null;
        var token = stop.Token;
        void Guard(Action run)
        {
            try { run(); }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { }
            catch (Exception ex)
            {
                Interlocked.CompareExchange(ref failure, ExceptionDispatchInfo.Capture(ex), null);
                stop.Cancel();
            }
        }
        void Send<TItem>(BlockingCollection<TItem> q, TItem item) where TItem : IDisposable
        {
            try { q.Add(item, token); }
            catch { item.Dispose(); throw; }
        }
        Task? decoder = null, encoder = null;
        try
        {
            decoder = Task.Factory.StartNew(() =>
            {
                try { Guard(() => { foreach (var item in source(token)) Send(decoded, item); }); }
                finally { decoded.CompleteAdding(); }
            }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
            encoder = Task.Factory.StartNew(() => Guard(() =>
            {
                foreach (var item in ready.GetConsumingEnumerable(token))
                    using (item) sink(item, token);
            }), CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
            Guard(() => transform(Borrow(decoded.GetConsumingEnumerable(token)), item => Send(ready, item), token));
            ready.CompleteAdding();
            encoder.GetAwaiter().GetResult();
        }
        finally
        {
            stop.Cancel();
            decoder?.GetAwaiter().GetResult();
            encoder?.GetAwaiter().GetResult();
            while (decoded.TryTake(out var frame)) frame.Dispose();
            while (ready.TryTake(out var item)) item.Dispose();
        }
        failure?.Throw();
        cancel.ThrowIfCancellationRequested();
    }
}
