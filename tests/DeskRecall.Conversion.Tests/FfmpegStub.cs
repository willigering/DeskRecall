using System.Diagnostics;
using System.Runtime.InteropServices;

namespace DeskRecall.Conversion.Tests;

/// <summary>Baut kleine, plattformgerechte ffmpeg-Attrappen mit dem .NET SDK, damit die Tests ohne installiertes FFmpeg laufen.</summary>
static class FfmpegStub
{
    static readonly Lazy<string> Built = new(Build);

    const string Source = """
using System;
using System.IO;
using System.Threading;
var dir = Path.GetDirectoryName(Environment.ProcessPath!)!;
var name = Path.GetFileNameWithoutExtension(Environment.ProcessPath!)!;
if (File.Exists(Path.Combine(dir, "hang.marker"))) { Thread.Sleep(60000); return 1; }
if (File.Exists(Path.Combine(dir, "fake.marker")))
{
    Console.Error.WriteLine("Traceback (most recent call last):");
    Console.Error.WriteLine("ModuleNotFoundError: No module named 'ffmpeg'");
    return 1;
}
var a = string.Join(" ", args);
if (a.Contains("-encoders")) { Console.WriteLine("Encoders:"); Console.WriteLine(" V..... libx264"); return 0; }
Console.WriteLine((name.StartsWith("ffprobe") ? "ffprobe" : "ffmpeg") + " version 7.0-test Copyright (c) test");
return 0;
""";

    static string Build()
    {
        var dir = Path.Combine(Path.GetTempPath(), "dc-ffstub-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, "stub.csproj"),
            "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><OutputType>Exe</OutputType><TargetFramework>net8.0</TargetFramework><ImplicitUsings>enable</ImplicitUsings><Nullable>enable</Nullable></PropertyGroup></Project>");
        File.WriteAllText(Path.Combine(dir, "Program.cs"), Source);
        var rid = (OperatingSystem.IsWindows() ? "win-" : "linux-") + (RuntimeInformation.OSArchitecture == Architecture.Arm64 ? "arm64" : "x64");
        var psi = new ProcessStartInfo("dotnet", $"publish \"{Path.Combine(dir, "stub.csproj")}\" -c Release -r {rid} --self-contained true -p:PublishSingleFile=true -o \"{Path.Combine(dir, "out")}\" --nologo")
        { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
        psi.Environment["DOTNET_CLI_TELEMETRY_OPTOUT"] = "1";
        using var p = Process.Start(psi)!;
        var log = p.StandardOutput.ReadToEnd() + p.StandardError.ReadToEnd();
        p.WaitForExit();
        var exe = Path.Combine(dir, "out", OperatingSystem.IsWindows() ? "stub.exe" : "stub");
        if (p.ExitCode != 0 || !File.Exists(exe)) throw new InvalidOperationException("Attrappe konnte nicht gebaut werden: " + log);
        return exe;
    }

    /// <summary>Legt tool (ffmpeg/ffprobe) in dir ab. kind: real, fake oder hang.</summary>
    public static string Place(string dir, string tool, string kind)
    {
        Directory.CreateDirectory(dir);
        var target = Path.Combine(dir, FfmpegLocator.Exe(tool));
        File.Copy(Built.Value, target, true);
        if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(target, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        foreach (var m in new[] { "fake.marker", "hang.marker" }) { var mp = Path.Combine(dir, m); if (File.Exists(mp)) File.Delete(mp); }
        if (kind != "real") File.WriteAllText(Path.Combine(dir, kind + ".marker"), "1");
        return target;
    }
}
