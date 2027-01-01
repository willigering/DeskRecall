using System.IO;
using System.IO.Compression;
using System.Net.Http;
using DeskRecall.Conversion;
using DeskRecall.Conversion.Ui;

namespace DeskRecall.Conversion.Ui.Services;

/// <summary>Lädt auf Wunsch FFmpeg (BtbN-Builds auf GitHub) in den Desk-Control-Datenordner.</summary>
internal static class FfmpegDownloader
{
    const string Url = "https://github.com/BtbN/FFmpeg-Builds/releases/download/latest/ffmpeg-master-latest-win64-gpl.zip";

    const string ChecksumUrl = "https://github.com/BtbN/FFmpeg-Builds/releases/download/latest/checksums.sha256";
    const string AssetName = "ffmpeg-master-latest-win64-gpl.zip";

    /// <summary>Prüft die SHA-256-Summe gegen die von BtbN veröffentlichte checksums.sha256, falls sie erreichbar ist.</summary>
    static async Task<string> VerifyChecksumAsync(HttpClient http, string zip, CancellationToken ct)
    {
        string sums;
        try
        {
            using var resp = await http.GetAsync(ChecksumUrl, ct).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode) return "Prüfsumme nicht verfügbar (HTTP " + (int)resp.StatusCode + "), Download ungeprüft übernommen.";
            sums = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex) { return "Prüfsumme nicht abrufbar (" + ex.Message + "), Download ungeprüft übernommen."; }

        string? expected = null;
        foreach (var line in sums.Split('\n'))
        {
            var parts = line.Trim().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length >= 2 && parts[^1].TrimStart('*') == AssetName) { expected = parts[0].ToLowerInvariant(); break; }
        }
        if (expected is null) return "Prüfsumme für " + AssetName + " nicht in der Liste, Download ungeprüft übernommen.";
        string actual;
        await using (var fs = File.OpenRead(zip))
            actual = Convert.ToHexString(await System.Security.Cryptography.SHA256.HashDataAsync(fs, ct).ConfigureAwait(false)).ToLowerInvariant();
        if (actual != expected)
            throw new InvalidDataException("Die Prüfsumme des Downloads stimmt nicht. Der Download wurde verworfen.");
        return "Prüfsumme stimmt (SHA-256 " + actual + ").";
    }

    public static string TargetDirectory => Path.Combine(AppPaths.DataDirectory, "ffmpeg");

    public static async Task DownloadAsync(IProgress<double> progress, CancellationToken ct)
    {
        Directory.CreateDirectory(TargetDirectory);
        var zip = Path.Combine(Path.GetTempPath(), "deskcontrol-ffmpeg-" + Guid.NewGuid().ToString("N") + ".zip");
        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(30) };
            http.DefaultRequestHeaders.UserAgent.ParseAdd("DeskControl-FFmpeg");
            using (var resp = await http.GetAsync(Url, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false))
            {
                resp.EnsureSuccessStatusCode();
                var total = resp.Content.Headers.ContentLength ?? 0;
                await using var src = await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
                await using var dst = File.Create(zip);
                var buffer = new byte[81920];
                long read = 0;
                int n;
                while ((n = await src.ReadAsync(buffer, ct).ConfigureAwait(false)) > 0)
                {
                    await dst.WriteAsync(buffer.AsMemory(0, n), ct).ConfigureAwait(false);
                    read += n;
                    if (total > 0) progress.Report(0.9 * read / total);
                }
            }

            var check = await VerifyChecksumAsync(http, zip, ct).ConfigureAwait(false);
            Log.Info("FFmpeg-Download: " + check);

            var found = 0;
            using (var archive = ZipFile.OpenRead(zip))
            {
                foreach (var entry in archive.Entries)
                {
                    var name = entry.Name.ToLowerInvariant();
                    if (name is not ("ffmpeg.exe" or "ffprobe.exe")) continue;
                    if (!entry.FullName.Replace('\\', '/').Contains("/bin/", StringComparison.OrdinalIgnoreCase)) continue;
                    entry.ExtractToFile(Path.Combine(TargetDirectory, name), overwrite: true);
                    found++;
                }
            }
            if (found == 0) throw new InvalidDataException("Im Download wurde kein ffmpeg.exe gefunden.");
            FfmpegLocator.ClearCache();
            var exe = Path.Combine(TargetDirectory, "ffmpeg.exe");
            if (!FfmpegLocator.Validate(exe, out var reason))
                throw new InvalidDataException("Das heruntergeladene FFmpeg ließ sich nicht starten: " + reason);
            progress.Report(1);
            Log.Info("FFmpeg heruntergeladen nach " + TargetDirectory);
        }
        finally
        {
            try { if (File.Exists(zip)) File.Delete(zip); } catch { }
        }
    }
}
