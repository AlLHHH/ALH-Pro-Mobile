using System;

namespace ALHProMobile.Services;

// Only the counter and next allowed time survive a restart. A prompt belongs
// to its own completion screen and must never be replayed at app launch.
internal sealed class SupportReminder
{
    private long sequence;
    internal long Pending { get; private set; }
    internal void Clear() => Pending = 0;

    internal int Complete(BatchResult batch, int requested, int count)
    {
        if (requested <= 0 || batch.Done != requested || batch.Failed != 0 ||
            batch.Stopped != 0 || batch.Outputs?.Count != requested)
            return count;

        int next = count is >= 0 and <= 2 ? (count + 1) % 3 : 1;
        if (next == 0) Pending = ++sequence;
        return next;
    }

    internal bool Claim(long id, long now, long nextAllowed, Func<bool> draw)
    {
        if (id == 0 || id != Pending) return false;
        Clear();
        return now >= nextAllowed && draw();
    }

    internal static long NextAllowed(DateTimeOffset now, bool engaged) =>
        now.AddDays(engaged ? 7 : 1).ToUnixTimeSeconds();
}
