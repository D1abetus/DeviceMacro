using System.Security.Cryptography;

namespace DeviceMacro.Core;

/// <summary>Downloads the large files that some parts need, and checks that they are the right ones.</summary>
static class ModelFile
{
    /// <param name="to">What is left there after an error is not to be used.</param>
    /// <param name="what">What the file is for, for the errors.</param>
    public static async Task Get(HttpClient web, string address, string sha256, string to, string what, Action<double> progress, CancellationToken stop)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(to)!);
        try
        {
            using var answer = await web.GetAsync(address, HttpCompletionOption.ResponseHeadersRead, stop).ConfigureAwait(false);
            answer.EnsureSuccessStatusCode();
            double total = answer.Content.Headers.ContentLength ?? 0;
            await using var from = await answer.Content.ReadAsStreamAsync(stop).ConfigureAwait(false);
            await using var file = File.Create(to);
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            var buffer = new byte[1 << 20];
            long done = 0;
            for (int n; (n = await ReadSoon(from, buffer, what, stop).ConfigureAwait(false)) > 0; progress(total > 0 ? done / total : 0))
            {
                await file.WriteAsync(buffer.AsMemory(0, n), stop).ConfigureAwait(false);
                hash.AppendData(buffer, 0, n);
                done += n;
            }
            if (Convert.ToHexStringLower(hash.GetHashAndReset()) != sha256) throw new InvalidDataException($"The downloaded file for {what} is damaged. Try again.");
        }
        catch (HttpRequestException e) { throw new IOException($"The file for {what} could not be downloaded: {e.Message}", e); }
    }

    /// <summary>A connection that goes quiet would otherwise wait forever.</summary>
    static async Task<int> ReadSoon(Stream from, byte[] buffer, string what, CancellationToken stop)
    {
        using var late = CancellationTokenSource.CreateLinkedTokenSource(stop);
        late.CancelAfter(TimeSpan.FromSeconds(60));
        try { return await from.ReadAsync(buffer, late.Token).ConfigureAwait(false); }
        catch (OperationCanceledException) when (!stop.IsCancellationRequested) { throw new IOException($"The download of the file for {what} stopped. Try again."); }
    }
}
