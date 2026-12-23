namespace ClubControl.Shared.Games;

/// <summary>Downloads a file and gives up when nothing comes any more. HttpClient's own time limit ends once the first bytes are there.</summary>
public static class FileDownload
{
    public static async Task ToFileAsync(HttpClient http, string url, string path, TimeSpan silence, CancellationToken stop)
    {
        using var quiet = CancellationTokenSource.CreateLinkedTokenSource(stop);
        quiet.CancelAfter(silence);
        try
        {
            await using var from = await http.GetStreamAsync(url, quiet.Token);
            await using var to = new FileStream(path, FileMode.Create);
            var buffer = new byte[128 * 1024];
            int count;
            while ((count = await from.ReadAsync(buffer, quiet.Token)) > 0)
            {
                quiet.CancelAfter(silence);
                await to.WriteAsync(buffer.AsMemory(0, count), stop);
            }
        }
        catch (OperationCanceledException) when (!stop.IsCancellationRequested)
        {
            throw new TimeoutException($"The download stopped: nothing came for {silence.TotalSeconds:0} seconds.");
        }
    }
}
