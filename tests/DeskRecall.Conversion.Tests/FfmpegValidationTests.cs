using DeskRecall.Conversion;

namespace DeskRecall.Conversion.Tests;

public class FfmpegValidationTests : IDisposable
{
    readonly string _root = Path.Combine(Path.GetTempPath(), "dc-ffval-" + Guid.NewGuid().ToString("N"));
    readonly string? _oldPath = Environment.GetEnvironmentVariable("PATH");

    public FfmpegValidationTests() => Directory.CreateDirectory(_root);
    public void Dispose()
    {
        Environment.SetEnvironmentVariable("PATH", _oldPath);
        try { Directory.Delete(_root, true); } catch { }
    }

    string Fake(string dir)
    {
        Directory.CreateDirectory(dir);
        var exe = Path.Combine(dir, FfmpegLocator.Exe("ffmpeg"));
        File.WriteAllText(exe, "#!/bin/sh\necho 'Traceback (most recent call last):' >&2\necho \"ModuleNotFoundError: No module named 'ffmpeg'\" >&2\nexit 1\n");
        if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(exe, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        return exe;
    }

    string Real(string dir)
    {
        Directory.CreateDirectory(dir);
        var exe = Path.Combine(dir, FfmpegLocator.Exe("ffmpeg"));
        File.Copy("/usr/bin/ffmpeg", exe, true);
        return exe;
    }

    [Fact]
    public void Fake_ffmpeg_wird_abgelehnt()
    {
        var fake = Fake(Path.Combine(_root, "fake"));
        Assert.False(FfmpegLocator.Validate(fake, out var reason));
        Assert.Contains("beginnt nicht", reason);
    }

    [Fact]
    public void Echtes_ffmpeg_wird_angenommen_und_Version_gemerkt()
    {
        var real = Real(Path.Combine(_root, "real"));
        Assert.True(FfmpegLocator.Validate(real, out _));
        Assert.StartsWith("7.", FfmpegLocator.VersionOf(real));
    }

    [Fact]
    public void Ungueltiger_konfigurierter_Pfad_wird_uebersprungen()
    {
        Environment.SetEnvironmentVariable("PATH", "");
        var fake = Fake(Path.Combine(_root, "gewaehlt"));
        var real = Real(Path.Combine(_root, "app"));
        var found = FfmpegLocator.Locate(fake, Path.Combine(_root, "app"), Path.Combine(_root, "leer"));
        Assert.NotNull(found);
        Assert.Equal(Path.GetFullPath(real), found!.Ffmpeg);
    }

    [Fact]
    public void Fake_im_PATH_wird_uebersprungen_und_naechster_genommen()
    {
        var fakeDir = Path.Combine(_root, "binfake");
        Fake(fakeDir);
        var realDir = Path.Combine(_root, "binreal");
        Real(realDir);
        Environment.SetEnvironmentVariable("PATH", fakeDir + Path.PathSeparator + realDir);
        var found = FfmpegLocator.Locate(null, Path.Combine(_root, "nix"), Path.Combine(_root, "leer"));
        Assert.NotNull(found);
        Assert.Equal(Path.GetFullPath(Path.Combine(realDir, "ffmpeg")), found!.Ffmpeg);
    }

    [Fact]
    public void Python_Scripts_Ordner_im_PATH_wird_uebersprungen()
    {
        var pyDir = Path.Combine(_root, "Python310", "Scripts");
        var py = Real(pyDir); // selbst ein echtes FFmpeg dort wird im PATH nicht genommen
        Environment.SetEnvironmentVariable("PATH", pyDir);
        Assert.True(FfmpegLocator.IsPythonScriptsFolder(pyDir));
        Assert.DoesNotContain(py, FfmpegLocator.AllOnPath("ffmpeg"));
        var found = FfmpegLocator.Locate(null, Path.Combine(_root, "nix"), Path.Combine(_root, "leer"), Path.Combine(_root, "daten"));
        Assert.True(found is null || !found.Ffmpeg.StartsWith(pyDir, StringComparison.Ordinal));
    }

    [Fact]
    public void Datenordner_hat_Vorrang_vor_PATH()
    {
        var pathDir = Path.Combine(_root, "pfad");
        Real(pathDir);
        var data = Path.Combine(_root, "daten");
        var own = Real(Path.Combine(data, "ffmpeg"));
        Environment.SetEnvironmentVariable("PATH", pathDir);
        var found = FfmpegLocator.Locate(null, Path.Combine(_root, "nix"), Path.Combine(_root, "leer"), data);
        Assert.Equal(Path.GetFullPath(own), found!.Ffmpeg);
    }

    [Fact]
    public void Cache_wird_ungueltig_wenn_sich_die_Datei_aendert()
    {
        var dir = Path.Combine(_root, "wechsel");
        var exe = Fake(dir);
        Assert.False(FfmpegLocator.Validate(exe, out _));
        File.Copy("/usr/bin/ffmpeg", exe, true);
        File.SetLastWriteTimeUtc(exe, DateTime.UtcNow.AddMinutes(1));
        Assert.True(FfmpegLocator.Validate(exe, out _));
    }

    [Fact]
    public void Haengender_Kandidat_wird_nach_Zeitlimit_abgelehnt()
    {
        var dir = Path.Combine(_root, "haengt");
        Directory.CreateDirectory(dir);
        var exe = Path.Combine(dir, "ffmpeg");
        File.WriteAllText(exe, "#!/bin/sh\nsleep 30\n");
        File.SetUnixFileMode(exe, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        var sw = System.Diagnostics.Stopwatch.StartNew();
        Assert.False(FfmpegLocator.Validate(exe, out var reason));
        Assert.Contains("rechtzeitig", reason);
        Assert.True(sw.Elapsed < TimeSpan.FromSeconds(12));
    }

    [Fact]
    public void Abgelehnte_Kandidaten_werden_mit_Grund_protokolliert()
    {
        var logged = new List<string>();
        FfmpegLocator.LogRejected = m => { lock (logged) logged.Add(m); };
        try
        {
            Environment.SetEnvironmentVariable("PATH", "");
            var fake = Fake(Path.Combine(_root, "log"));
            FfmpegLocator.Locate(fake, Path.Combine(_root, "nix"), Path.Combine(_root, "leer"));
            Assert.Contains(logged, m => m.Contains(fake) && m.Contains("abgelehnt"));
        }
        finally { FfmpegLocator.LogRejected = null; }
    }
}
