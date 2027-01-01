using System.IO;
using System.Diagnostics;
using System.Text;
using System.Text.Json;
using DeskRecall.Conversion.Ui;
using DeskRecall.Conversion;

namespace DeskRecall.Conversion.Ui.Services;

internal sealed class ConversionProgress
{
    public double? Fraction { get; init; }
    public string Status { get; init; } = "";
    public long? BytesWritten { get; init; }
    public bool Finished { get; init; }
    public bool Failed { get; init; }
    public string? Error { get; init; }
}

internal sealed class ConversionService
{
    readonly string _appDirectory;
    readonly string _dataDirectory;
    readonly Func<string?> _configuredFfmpeg;

    public ConversionService(string appDirectory, string dataDirectory, Func<string?> configuredFfmpeg)
    {
        _appDirectory = appDirectory;
        _dataDirectory = dataDirectory;
        _configuredFfmpeg = configuredFfmpeg;
    }

    public FfmpegPaths? LocateFfmpeg()
    {
        // Das von Convy selbst geladene FFmpeg hat Vorrang vor irgendeiner (evtl. alten) Version im PATH.
        var own = Path.Combine(_dataDirectory, "ffmpeg", FfmpegLocator.Exe("ffmpeg"));
        if (string.IsNullOrWhiteSpace(_configuredFfmpeg()) && File.Exists(own))
        {
            var ownTools = FfmpegLocator.Locate(own, null, null);
            if (ownTools is not null) return ownTools;
        }
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        return FfmpegLocator.Locate(_configuredFfmpeg(), _appDirectory, local)
            ?? FfmpegLocator.Locate(null, Path.Combine(_dataDirectory, "ffmpeg"), null);
    }

    /// <summary>Holt ein verkleinertes Vorschaubild an der gewünschten Stelle (für die Bildauswahl).</summary>
    public async Task<string?> ExtractPreviewAsync(string path, double seconds, CancellationToken ct)
    {
        var tools = LocateFfmpeg();
        if (tools is null) return null;
        var tmp = Path.Combine(Path.GetTempPath(), "convy-vorschau-" + Guid.NewGuid().ToString("N") + ".jpg");
        var psi = new ProcessStartInfo
        {
            FileName = tools.Ffmpeg,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardError = true,
            RedirectStandardOutput = true
        };
        foreach (var a in new[] { "-hide_banner", "-loglevel", "error", "-y", "-ss", seconds.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture),
                     "-i", path, "-frames:v", "1", "-an", "-vf", "scale='min(960,iw)':-2", "-q:v", "4", tmp })
            psi.ArgumentList.Add(a);
        try
        {
            using var proc = Process.Start(psi);
            if (proc is null) return null;
            proc.PriorityClass = ProcessPriorityClass.BelowNormal;
            var o = proc.StandardOutput.ReadToEndAsync();
            var e = proc.StandardError.ReadToEndAsync();
            using (ct.Register(() => { try { proc.Kill(); } catch { } }))
                await proc.WaitForExitAsync(CancellationToken.None).ConfigureAwait(false);
            if (ct.IsCancellationRequested) { TryDelete(tmp); return null; }
            return proc.ExitCode == 0 && File.Exists(tmp) ? tmp : null;
        }
        catch (Exception ex) { Log.Error("Vorschaubild fehlgeschlagen.", ex); return null; }
    }

    public MediaInfo? Probe(string path)
    {
        var family = FileClassifier.Classify(path);
        if (family == MediaFamily.Image)
        {
            try { return ImageConversion.Probe(path); }
            catch (Exception ex)
            {
                Log.Error("Bild konnte nicht gelesen werden: " + path, ex);
                return new MediaInfo { FileSize = TryLength(path) };
            }
        }
        var tools = LocateFfmpeg();
        if (tools?.Ffprobe is null) return new MediaInfo { FileSize = TryLength(path), HasVideo = family == MediaFamily.Video, HasAudio = family is MediaFamily.Audio or MediaFamily.Video };
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = tools.Ffprobe,
                ArgumentList = { "-v", "quiet", "-print_format", "json", "-show_format", "-show_streams", path },
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
                StandardOutputEncoding = Encoding.UTF8
            };
            using var proc = Process.Start(psi);
            if (proc is null) return null;
            var stdout = proc.StandardOutput.ReadToEndAsync();
            var stderr = proc.StandardError.ReadToEndAsync();
            if (!proc.WaitForExit(15_000))
            {
                try { proc.Kill(entireProcessTree: true); } catch { }
                Log.Error("ffprobe-Zeitlimit erreicht: " + path);
                return new MediaInfo { FileSize = TryLength(path) };
            }
            var json = stdout.GetAwaiter().GetResult();
            _ = stderr.GetAwaiter().GetResult();
            if (proc.ExitCode != 0 || string.IsNullOrWhiteSpace(json)) return new MediaInfo { FileSize = TryLength(path) };
            var info = FfprobeJsonParser.Parse(json, TryLength(path));
            return info;
        }
        catch (Exception ex)
        {
            Log.Error("ffprobe ist fehlgeschlagen: " + path, ex);
            return new MediaInfo { FileSize = TryLength(path) };
        }
    }

    public bool NeedsFfmpeg(ConversionPlan plan)
        => plan.SourceFamily != MediaFamily.Image || plan.Category != CategoryKind.Image;

    public async Task<string> ConvertAsync(ConversionPlan plan, IProgress<ConversionProgress> progress, CancellationToken cancellationToken)
    {
        if (OutputPaths.SamePath(plan.SourcePath, plan.OutputPath))
            throw new InvalidOperationException("Ziel und Original sind dieselbe Datei. Bitte einen anderen Namen wählen.");
        if (!File.Exists(plan.SourcePath))
            throw new FileNotFoundException("Die Datei wurde nicht gefunden: " + plan.SourcePath);
        var dir = Path.GetDirectoryName(plan.OutputPath);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        if (plan.SourceFamily == MediaFamily.Image && plan.Category == CategoryKind.Image)
        {
            return await ConvertImageAsync(plan, progress, cancellationToken).ConfigureAwait(false);
        }


        var tools = LocateFfmpeg() ?? throw new InvalidOperationException(ConversionErrors.FfmpegMissing);
        var info = await Task.Run(() => Probe(plan.SourcePath), cancellationToken).ConfigureAwait(false);
        if (plan.Category == CategoryKind.Audio && info is { HasAudio: false } && tools.Ffprobe is not null && info.Duration is not null)
            throw new InvalidOperationException("Diese Datei hat keine Tonspur. Daraus lässt sich keine Audiodatei erstellen.");
        if (plan.Format.Id == "gif" && plan.Profile.Settings.GifMaxSourceRatio is double ratio && info is { FileSize: > 0 })
            return await ConvertGifWithinBudgetAsync(plan, tools, info, ratio, progress, cancellationToken).ConfigureAwait(false);
        try
        {
            return await RunFfmpegAsync(plan, tools, info, null, null, progress, cancellationToken).ConfigureAwait(false);
        }
        catch (InvalidOperationException) when (plan.Profile.Settings.ExportFrame && (plan.FrameAtSeconds ?? plan.Profile.Settings.FrameAtSeconds ?? 1) > 0 && !cancellationToken.IsCancellationRequested)
        {
            // Sehr kurze Videos oder unbekannte Länge: das Einzelbild an der gewählten Stelle fehlt. Dann das erste Bild nehmen.
            Log.Info("Einzelbild an der gewählten Stelle fehlgeschlagen, versuche das erste Bild.");
            return await RunFfmpegAsync(plan with { FrameAtSeconds = 0 }, tools, info, null, null, progress, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>GIF wird so lange mit weniger Auflösung/Bildrate neu erzeugt, bis es im Größenbudget zum Video liegt.</summary>
    async Task<string> ConvertGifWithinBudgetAsync(ConversionPlan plan, FfmpegPaths tools, MediaInfo info, double ratio, IProgress<ConversionProgress> progress, CancellationToken ct)
    {
        var limit = (long)(info.FileSize * ratio);
        var s = plan.Profile.Settings;
        var height = Math.Min(s.MaxHeight ?? 720, info.Height ?? int.MaxValue);
        double fps = Math.Min(s.Fps ?? 15, info.Fps ?? 30);
        string status = "";
        for (var attempt = 1; attempt <= 5; attempt++)
        {
            status = await RunFfmpegAsync(plan, tools, info, height, (int)Math.Round(fps), progress, ct).ConfigureAwait(false);
            var size = new FileInfo(plan.OutputPath).Length;
            Log.Info($"GIF Versuch {attempt}: {size} Bytes bei {height}p/{fps:0} fps (Ziel höchstens {limit}).");
            if (size <= limit || (height <= 160 && fps <= 5)) break;
            // Größe wächst etwa mit Höhe² × Bildrate: beides gleichmäßig senken.
            var k = Math.Pow(limit / (double)size * 0.9, 1.0 / 3.0);
            height = Math.Max(160, (int)(height * k) / 2 * 2);
            fps = Math.Max(5, fps * k);
        }
        var final = new FileInfo(plan.OutputPath).Length;
        return $"Fertig – {SizeFormatter.FormatBytes(final)} ({final * 100.0 / Math.Max(1, info.FileSize):0} % des Videos)";
    }

    async Task<string> RunFfmpegAsync(ConversionPlan plan, FfmpegPaths tools, MediaInfo? info, int? gifHeight, int? gifFps, IProgress<ConversionProgress> progress, CancellationToken cancellationToken)
    {
        var caps = await Task.Run(() => FfmpegCapabilities.Get(tools.Ffmpeg), cancellationToken).ConfigureAwait(false);
        try
        {
            return await RunFfmpegOnceAsync(plan, tools, info, gifHeight, gifFps, caps, minimal: false, progress, cancellationToken).ConfigureAwait(false);
        }
        catch (FfmpegFailedException ex) when (ex.OptionOrEncoderProblem && !cancellationToken.IsCancellationRequested)
        {
            // Zweiter Versuch mit einfachem, sicherem Aufruf (ohne Zusatzoptionen, mit vorhandenem Ersatz-Encoder).
            Log.Info("FFmpeg meldet eine unbekannte Option oder einen fehlenden Encoder. Zweiter Versuch mit einfachem Aufruf.");
            TryDelete(plan.OutputPath);
            try
            {
                return await RunFfmpegOnceAsync(plan, tools, info, gifHeight, gifFps, caps, minimal: true, progress, cancellationToken).ConfigureAwait(false);
            }
            catch (FfmpegFailedException ex2)
            {
                throw new InvalidOperationException(ConversionErrors.ForFfmpegFailure(ex2.ShortError, plan, caps));
            }
        }
        catch (FfmpegFailedException ex)
        {
            throw new InvalidOperationException(ConversionErrors.ForFfmpegFailure(ex.ShortError, plan, caps));
        }
    }

    async Task<string> RunFfmpegOnceAsync(ConversionPlan plan, FfmpegPaths tools, MediaInfo? info, int? gifHeight, int? gifFps, FfmpegCapabilities caps, bool minimal, IProgress<ConversionProgress> progress, CancellationToken cancellationToken)
    {
        var job = FfmpegArgumentBuilder.Build(plan.SourcePath, plan.OutputPath, plan.Profile, plan.Format, info, plan.FrameAtSeconds, gifHeight, gifFps, caps, minimal);
        var parser = new FfmpegProgressParser(info?.Duration);

        var psi = new ProcessStartInfo
        {
            FileName = tools.Ffmpeg,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8
        };
        foreach (var arg in job.Arguments) psi.ArgumentList.Add(arg);
        Log.Info(caps.Describe() + (minimal ? " – einfacher Aufruf" : ""));
        Log.Info("FFmpeg-Aufruf: \"" + tools.Ffmpeg + "\" " + string.Join(" ", job.Arguments.Select(a => "\"" + a + "\"")));

        using var proc = new Process { StartInfo = psi, EnableRaisingEvents = true };
        var stderr = new StringBuilder();
        proc.ErrorDataReceived += (_, e) =>
        {
            if (e.Data is null) return;
            lock (stderr) stderr.AppendLine(e.Data);
        };

        if (!proc.Start()) throw new InvalidOperationException("FFmpeg konnte nicht gestartet werden.");
        try { proc.PriorityClass = ProcessPriorityClass.BelowNormal; } catch { }
        proc.BeginErrorReadLine();

        var stdoutTask = Task.Run(async () =>
        {
            var buffer = new char[1024];
            while (true)
            {
                var n = await proc.StandardOutput.ReadAsync(buffer, 0, buffer.Length).ConfigureAwait(false);
                if (n <= 0) break;
                parser.Feed(new string(buffer, 0, n));
                progress.Report(new ConversionProgress
                {
                    Fraction = parser.Fraction,
                    BytesWritten = parser.TotalSize,
                    Status = parser.Fraction is double f
                        ? $"{f * 100:0} %"
                        : "Umwandlung läuft …"
                });
            }
            parser.Flush();
        }, cancellationToken);

        try
        {
            await using var reg = cancellationToken.Register(() =>
            {
                try { if (!proc.HasExited) proc.Kill(entireProcessTree: true); } catch { }
            });
            await Task.WhenAll(stdoutTask, proc.WaitForExitAsync(cancellationToken)).ConfigureAwait(false);
            // Warten, bis auch die Fehlerausgabe vollständig gelesen ist.
            proc.WaitForExit();
        }
        catch (OperationCanceledException)
        {
            try { if (!proc.HasExited) proc.Kill(entireProcessTree: true); } catch { }
            TryDelete(plan.OutputPath);
            throw;
        }
        catch
        {
            try { if (!proc.HasExited) proc.Kill(entireProcessTree: true); } catch { }
            TryDelete(plan.OutputPath);
            throw;
        }

        if (cancellationToken.IsCancellationRequested)
        {
            TryDelete(plan.OutputPath);
            throw new OperationCanceledException();
        }

        if (proc.ExitCode != 0 || !File.Exists(plan.OutputPath))
        {
            TryDelete(plan.OutputPath);
            var err = TrimError(stderr.ToString());
            Log.Error("ffmpeg endete mit Code " + proc.ExitCode + ". " + err + " | Argumente: " + string.Join(" ", job.Arguments.Select(a => "\"" + a + "\"")));
            lock (stderr) Log.Error("ffmpeg-Ausgabe: " + stderr.ToString().Replace("\r", "").Replace("\n", " ¶ "));
            var full = stderr.ToString();
            throw new FfmpegFailedException(err, FfmpegFailedException.IsOptionOrEncoderProblem(full));
        }

        var length = new FileInfo(plan.OutputPath).Length;
        var doneText = "Fertig – " + SizeFormatter.FormatBytes(length);
        progress.Report(new ConversionProgress
        {
            Fraction = 1,
            Finished = true,
            BytesWritten = length,
            Status = doneText
        });
        return doneText;
    }

    async Task<string> ConvertImageAsync(ConversionPlan plan, IProgress<ConversionProgress> progress, CancellationToken cancellationToken)
    {
        progress.Report(new ConversionProgress { Status = "Bild wird umgewandelt …", Fraction = 0.1 });
        var result = await Task.Run(() => ImageConversion.Convert(plan.SourcePath, plan.OutputPath, plan.Profile, cancellationToken), cancellationToken).ConfigureAwait(false);
        if (!File.Exists(plan.OutputPath)) throw new InvalidOperationException("Die Bilddatei konnte nicht geschrieben werden.");
        var length = new FileInfo(plan.OutputPath).Length;
        var status = "Fertig – " + SizeFormatter.FormatBytes(length);
        if (plan.Profile.Settings.SmartShrink)
        {
            status += result.Smaller
                ? $" (Original {SizeFormatter.FormatBytes(result.SourceBytes)}, {result.SavedFraction * 100:0} % gespart)"
                : $" – das Original ({SizeFormatter.FormatBytes(result.SourceBytes)}) war schon sehr klein, mehr geht ohne sichtbaren Verlust nicht";
        }
        Log.Info($"Bild umgewandelt: {result.SourceBytes} → {length} Bytes ({plan.Format.Id}/{plan.Profile.Id})");
        progress.Report(new ConversionProgress
        {
            Fraction = 1,
            Finished = true,
            BytesWritten = length,
            Status = status
        });
        return status;
    }

    static void TryDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); }
        catch (Exception ex) { Log.Error("Unvollständige Ausgabedatei konnte nicht gelöscht werden: " + path, ex); }
    }

    static long TryLength(string path)
    {
        try { return new FileInfo(path).Length; }
        catch { return 0; }
    }

    static string TrimError(string stderr)
    {
        if (string.IsNullOrWhiteSpace(stderr)) return string.Empty;
        var lines = stderr.Split('\n')
            .Select(l => l.Trim())
            .Where(l => l.Length > 0 && !l.StartsWith("ffmpeg version", StringComparison.OrdinalIgnoreCase)
                        && !l.StartsWith("  built with", StringComparison.OrdinalIgnoreCase)
                        && !l.StartsWith("  configuration:", StringComparison.OrdinalIgnoreCase)
                        && !l.StartsWith("  lib", StringComparison.OrdinalIgnoreCase))
            .ToList();
        var last = lines.LastOrDefault(l => l.Contains("error", StringComparison.OrdinalIgnoreCase)) ?? lines.LastOrDefault();
        if (last is null) return string.Empty;
        return last.Length > 180 ? last[..180] + "…" : last;
    }
}

/// <summary>FFmpeg ist mit einem Fehler beendet worden.</summary>
internal sealed class FfmpegFailedException : InvalidOperationException
{
    public string ShortError { get; }
    public bool OptionOrEncoderProblem { get; }

    public FfmpegFailedException(string shortError, bool optionOrEncoderProblem) : base(shortError)
    {
        ShortError = shortError;
        OptionOrEncoderProblem = optionOrEncoderProblem;
    }

    public static bool IsOptionOrEncoderProblem(string stderr)
        => stderr.Contains("Option not found", StringComparison.OrdinalIgnoreCase)
           || stderr.Contains("Unrecognized option", StringComparison.OrdinalIgnoreCase)
           || stderr.Contains("Unknown encoder", StringComparison.OrdinalIgnoreCase)
           || stderr.Contains("Error selecting an encoder", StringComparison.OrdinalIgnoreCase)
           || stderr.Contains("Encoder not found", StringComparison.OrdinalIgnoreCase);
}
