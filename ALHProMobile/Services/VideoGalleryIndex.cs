using System;
using System.Threading;
using System.Threading.Tasks;

namespace ALHProMobile.Services;

// Only inspect the newly published movie. A successful write alone does not
// tell us whether another app's video picker can find a usable MediaStore row.
internal readonly record struct VideoGalleryIndex(string Mime, long Bytes, long DurationMs,
    int Width, int Height, bool Pending, string Path)
{
    internal bool Ready(long expectedBytes) =>
        !Pending && expectedBytes > 0 && Bytes == expectedBytes && DurationMs > 0 &&
        Width > 0 && Height > 0 && string.Equals(Mime, "video/mp4", StringComparison.OrdinalIgnoreCase);

    // The output is committed before this check. Never submit another copy
    // or roll back a saved item on a delayed scan, cancellation or error.
    internal static async Task<(string Uri, bool Ready)> ConfirmAsync(
        string uri, string legacyPath, long expectedBytes, Func<string, VideoGalleryIndex> read,
        Func<string, Task<string>> scan, CancellationToken ct)
    {
        bool legacy = legacyPath.Length > 0;
        if (legacy) uri = await scan(legacyPath).ConfigureAwait(false);
        if (uri.Length == 0) return (uri, false);
        var row = read(uri);
        if (row.Ready(expectedBytes)) return (uri, true);
        await Task.Delay(200, ct).ConfigureAwait(false);
        row = read(uri);
        if (!legacy && !row.Ready(expectedBytes) && !row.Pending && !string.IsNullOrEmpty(row.Path))
        {
            string refreshed = await scan(row.Path).ConfigureAwait(false);
            if (refreshed.Length > 0) uri = refreshed;
            row = read(uri);
        }
        return (uri, row.Ready(expectedBytes));
    }
}
