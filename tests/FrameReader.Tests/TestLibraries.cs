using System.Diagnostics;
using System.Text.RegularExpressions;
using FFmpeg.AutoGen;
using FrameReader;

/// <summary>
/// FRAMEREADER_FFMPEG_LIBS (an FFmpeg 8.1 shared build's folder with ffmpeg; CI sets it), loaded the one way
/// FrameReader takes a folder: <see cref="FFmpegLibraries.Load"/>, before a test class uses the libraries.
/// </summary>
internal static class TestLibraries
{
    internal static string? Load()
    {
        string? dir = Environment.GetEnvironmentVariable("FRAMEREADER_FFMPEG_LIBS");
        if (dir is not null)
            FFmpegLibraries.Load(dir);
        return dir;
    }

    /// <summary>
    /// Whether only one of the folder's ffmpeg executable and its libraries is this FFmpeg version or newer: CI's
    /// executable (BtbN's month-end build) lags our libraries, so a test of what a point release changed can't expect
    /// the same bytes from both until it catches up.
    /// </summary>
    internal static bool OnlyOneSideHas(Version version)
    {
        string dir = Environment.GetEnvironmentVariable("FRAMEREADER_FFMPEG_LIBS")!;
        var psi = new ProcessStartInfo(Path.Combine(dir, OperatingSystem.IsWindows() ? "ffmpeg.exe" : "ffmpeg"), "-version") { RedirectStandardOutput = true };
        using var p = Process.Start(psi)!;
        string executable = p.StandardOutput.ReadToEnd();
        p.WaitForExit();
        return (Number(executable) >= version) != (Number(ffmpeg.av_version_info()) >= version);

        // "ffmpeg version 8.1.4 ...", "8.1.4", or BtbN's "n8.1.4-9-g29e619e767-20261231".
        static Version Number(string text) => Version.Parse(Regex.Match(text, @"\d+\.\d+(\.\d+)?").Value);
    }
}
