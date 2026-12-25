using System.Diagnostics;
using FrameReader;

/// <summary>
/// Remux.Copy against ffmpeg's command line: <c>ffmpeg -i IN -map ... -c copy -fflags +bitexact OUT</c>, byte for byte.
/// Needs FRAMEREADER_FFMPEG_LIBS (an FFmpeg 8.1 shared build's folder with ffmpeg); without it these do nothing.
/// </summary>
public class RemuxTests
{
    static readonly string? Libs = TestLibraries.Load();

    static string Ffmpeg(params string[] args)
    {
        var psi = new ProcessStartInfo(Path.Combine(Libs!, OperatingSystem.IsWindows() ? "ffmpeg.exe" : "ffmpeg"))
        { RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var a in args)
            psi.ArgumentList.Add(a);
        using var p = Process.Start(psi)!;
        var stderr = p.StandardError.ReadToEndAsync();
        string output = p.StandardOutput.ReadToEnd();
        p.WaitForExit();
        Assert.True(p.ExitCode == 0, stderr.Result);
        return output;
    }

    // Sources: H.264 (x264 in the test's ffmpeg) or MPEG-4 Part 2 video with AAC or MP3 audio, a second audio stream with
    // a language, subtitles, chapters and a start time that isn't 0 (MPEG-TS).
    const string Make = "-f lavfi -i testsrc2=s=320x240:r=25:d=3 -f lavfi -i sine=f=440:d=3 -f lavfi -i sine=f=660:d=3";

    [Theory]
    [InlineData("in.mp4", "-map 0 -map 1 -c:v mpeg4 -g 12 -c:a aac", "video.mp4", StreamSelection.Video, "-map 0:v")]
    [InlineData("in.mp4", "-map 0 -map 1 -c:v mpeg4 -g 12 -c:a aac", "audio.m4a", StreamSelection.Audio, "-map 0:a")]
    [InlineData("in.mp4", "-map 0 -map 1 -c:v mpeg4 -g 12 -c:a aac", "all.mkv", StreamSelection.All, "-map 0")]
    [InlineData("in.mkv", "-map 0 -map 1 -map 2 -c:v mpeg4 -g 12 -c:a libmp3lame -metadata:s:a:1 language=swe", "both.mp4", StreamSelection.Video | StreamSelection.Audio, "-map 0:v -map 0:a")]
    [InlineData("in.mkv", "-map 0 -map 1 -map 2 -c:v mpeg4 -g 12 -c:a libmp3lame -metadata:s:a:1 language=swe", "audio.mp3", StreamSelection.Audio, "-map 0:a:0")]
    [InlineData("in.ts", "-map 0 -map 1 -c:v mpeg4 -g 12 -c:a aac", "fromts.mp4", StreamSelection.All, "-map 0")]
    public void FileIsFfmpegs(string source, string make, string output, StreamSelection streams, string map)
    {
        if (Libs is null)
            return;
        string dir = Directory.CreateTempSubdirectory("framereader-remux-").FullName;
        try
        {
            string input = Path.Combine(dir, source), expected = Path.Combine(dir, "expected-" + output), actual = Path.Combine(dir, output);
            Ffmpeg(["-v", "error", "-y", .. Make.Split(' '), .. make.Split(' '), input]);
            Ffmpeg(["-v", "error", "-y", "-i", input, .. map.Split(' '), "-c", "copy", "-fflags", "+bitexact", expected]);

            // "-map 0:a:0" is the first audio stream: by index there.
            var options = map == "-map 0:a:0"
                ? new RemuxOptions { StreamIndices = [1], Bitexact = true }
                : new RemuxOptions { Streams = streams, Bitexact = true };
            Remux.Copy(input, actual, options);
            byte[] want = File.ReadAllBytes(expected), got = File.ReadAllBytes(actual);
            int first = 0;
            while (first < Math.Min(want.Length, got.Length) && want[first] == got[first])
                first++;
            Assert.True(want.AsSpan().SequenceEqual(got), $"{source} -> {output}: ffmpeg {want.Length} bytes, ours {got.Length}, first difference at {first}");
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void ChaptersAndMetadataCome()
    {
        if (Libs is null)
            return;
        string dir = Directory.CreateTempSubdirectory("framereader-remux-").FullName;
        try
        {
            string meta = Path.Combine(dir, "meta.txt"), input = Path.Combine(dir, "in.mkv"), expected = Path.Combine(dir, "expected.mp4"), actual = Path.Combine(dir, "out.mp4");
            File.WriteAllText(meta, ";FFMETADATA1\ntitle=Remux test\nartist=Someone\n[CHAPTER]\nTIMEBASE=1/1000\nSTART=0\nEND=1500\ntitle=One\n[CHAPTER]\nTIMEBASE=1/1000\nSTART=1500\nEND=3000\ntitle=Two\n");
            Ffmpeg(["-v", "error", "-y", .. Make.Split(' '), "-i", meta, "-map", "0", "-map", "1", "-map_metadata", "3", "-map_chapters", "3", "-c:v", "mpeg4", "-c:a", "aac", input]);
            Ffmpeg("-v", "error", "-y", "-i", input, "-map", "0", "-c", "copy", "-fflags", "+bitexact", expected);
            Remux.Copy(input, actual, new RemuxOptions { Bitexact = true });
            Assert.Equal(File.ReadAllBytes(expected), File.ReadAllBytes(actual));
            Assert.Throws<FrameReaderException>(() => Remux.Copy(input, Path.Combine(dir, "x.mp4"), new RemuxOptions { Streams = StreamSelection.Subtitle }));
            Assert.Throws<FrameReaderException>(() => Remux.Copy(input, Path.Combine(dir, "x.mp4"), new RemuxOptions { StreamIndices = [7] }));
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    // Start and End: ffmpeg's input -ss and -to with stream copy (the backlog's trimming, issue #23's tape splitter):
    // keyframe-aligned where there are B-frames and GOPs (H.264, MPEG-2), exact where every frame is a keyframe (DV,
    // FFV1 with -g 1 and PCM), the MPEG-TS input's start time not 0. -1: not set. DV in AVI and as raw .dv (the dv
    // muxer, which takes its audio as 48 kHz stereo PCM and writes it into the DV frames), each way and whole.
    // FFmpeg 8.1.4's mov muxer leaves the extradata of MPEG-2 video and MP2 out of their esds, so while only one of the
    // executable and the libraries has it, that MP4 is compared by its packets and timestamps rather than its bytes.
    [Theory]
    [InlineData("in.mp4", "-c:v libx264 -g 12 -bf 2 -c:a aac", "cut.mp4", 1300, 2600)]
    [InlineData("in.mp4", "-c:v libx264 -g 12 -bf 2 -c:a aac", "cut.mkv", 1300, -1)]
    [InlineData("in.mp4", "-c:v libx264 -g 12 -bf 2 -c:a aac", "head.mp4", -1, 2000)]
    [InlineData("in.avi", "-c:v dvvideo -s 720x576 -pix_fmt yuv420p -c:a pcm_s16le -ar 48000", "cut.avi", 520, 2200)]
    [InlineData("in.dv", "-c:v dvvideo -s 720x576 -pix_fmt yuv420p -c:a pcm_s16le -ar 48000 -ac 2", "cut.dv", 520, 2200)]
    [InlineData("in.dv", "-c:v dvvideo -s 720x576 -pix_fmt yuv420p -c:a pcm_s16le -ar 48000 -ac 2", "whole.dv", -1, -1)]
    [InlineData("in.dv", "-c:v dvvideo -s 720x576 -pix_fmt yuv420p -c:a pcm_s16le -ar 48000 -ac 2", "cut.avi", 520, 2200)]
    [InlineData("in.avi", "-c:v dvvideo -s 720x576 -pix_fmt yuv420p -c:a pcm_s16le -ar 48000 -ac 2", "cut.dv", 520, 2200)]
    [InlineData("in.mkv", "-c:v ffv1 -g 1 -c:a pcm_s16le", "cut.mkv", 1040, 2000)]
    [InlineData("in.ts", "-c:v mpeg2video -g 12 -bf 2 -c:a mp2", "cut.ts", 700, 2300)]
    [InlineData("in.ts", "-c:v mpeg2video -g 12 -bf 2 -c:a mp2", "cut.mp4", 700, 2300)]
    public void TrimIsFfmpegs(string source, string make, string output, int startMs, int endMs)
    {
        if (Libs is null)
            return;

        // Raw DV out needs the dv muxer: in FrameReader.Native since the build with zlib 1.4, and in full builds.
        // FFmpegLibrariesTests fails libraries without it, once, rather than each row here.
        if (output.EndsWith(".dv", StringComparison.Ordinal) && !FFmpegLibraries.HasMuxer("dv"))
            return;
        string dir = Directory.CreateTempSubdirectory("framereader-remux-").FullName;
        try
        {
            string input = Path.Combine(dir, source), expected = Path.Combine(dir, "expected-" + output), actual = Path.Combine(dir, output);
            Ffmpeg(["-v", "error", "-y", .. Make.Split(' '), "-map", "0", "-map", "1", .. make.Split(' '), input]);
            string[] cut = [.. startMs >= 0 ? new[] { "-ss", Seconds(startMs) } : [], .. endMs >= 0 ? new[] { "-to", Seconds(endMs) } : []];
            Ffmpeg(["-v", "error", "-y", .. cut, "-i", input, "-map", "0", "-c", "copy", "-fflags", "+bitexact", expected]);
            Remux.Copy(input, actual, new RemuxOptions
            {
                Start = startMs >= 0 ? TimeSpan.FromMilliseconds(startMs) : null,
                End = endMs >= 0 ? TimeSpan.FromMilliseconds(endMs) : null,
                Bitexact = true,
            });
            if (source == "in.ts" && output == "cut.mp4" && WritesShortEsds(ExecutableVersion()) != WritesShortEsds(global::FFmpeg.AutoGen.ffmpeg.av_version_info()))
            {
                string[] packets = Packets(expected);
                Assert.NotEmpty(packets);
                Assert.Equal(packets, Packets(actual));
                return;
            }

            byte[] want = File.ReadAllBytes(expected), got = File.ReadAllBytes(actual);
            int first = 0;
            while (first < Math.Min(want.Length, got.Length) && want[first] == got[first])
                first++;
            Assert.True(want.AsSpan().SequenceEqual(got), $"{source} -> {output}: ffmpeg {want.Length} bytes, ours {got.Length}, first difference at {first}");
        }
        finally
        {
            Directory.Delete(dir, true);
        }

        static string Seconds(int ms) => (ms / 1000.0).ToString(System.Globalization.CultureInfo.InvariantCulture);

        // "8.1.4", or BtbN's "n8.1.4-9-g29e619e767-20261231".
        static bool WritesShortEsds(string version) =>
            Version.Parse(System.Text.RegularExpressions.Regex.Match(version, @"\d+\.\d+(\.\d+)?").Value) >= new Version(8, 1, 4);

        static string ExecutableVersion() => Ffmpeg("-version").Split(' ')[2];

        // Every packet's stream, timestamps, duration, size and checksum, without framecrc's header (it has the extradata's).
        static string[] Packets(string path) =>
            [.. Ffmpeg("-v", "error", "-i", path, "-map", "0", "-c", "copy", "-f", "framecrc", "-").Split('\n').Where(l => !l.StartsWith('#'))];
    }

    // Chapters move with Start as ffmpeg moves them: those that end before it are left out, the one it falls in starts at 0.
    [Fact]
    public void TrimmedChaptersAreFfmpegs()
    {
        if (Libs is null)
            return;
        string dir = Directory.CreateTempSubdirectory("framereader-remux-").FullName;
        try
        {
            string meta = Path.Combine(dir, "meta.txt"), input = Path.Combine(dir, "in.mkv"), expected = Path.Combine(dir, "expected.mkv"), actual = Path.Combine(dir, "out.mkv");
            File.WriteAllText(meta, ";FFMETADATA1\n[CHAPTER]\nTIMEBASE=1/1000\nSTART=0\nEND=1000\ntitle=One\n[CHAPTER]\nTIMEBASE=1/1000\nSTART=1000\nEND=2000\ntitle=Two\n[CHAPTER]\nTIMEBASE=1/1000\nSTART=2000\nEND=3000\ntitle=Three\n");
            Ffmpeg(["-v", "error", "-y", .. Make.Split(' '), "-i", meta, "-map", "0", "-map", "1", "-map_chapters", "3", "-c:v", "ffv1", "-c:a", "pcm_s16le", input]);
            Ffmpeg("-v", "error", "-y", "-ss", "1.2", "-to", "2.5", "-i", input, "-map", "0", "-c", "copy", "-fflags", "+bitexact", expected);
            Remux.Copy(input, actual, new RemuxOptions { Start = TimeSpan.FromMilliseconds(1200), End = TimeSpan.FromMilliseconds(2500), Bitexact = true });
            Assert.Equal(File.ReadAllBytes(expected), File.ReadAllBytes(actual));
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void TrimNeedsEndAfterStart()
    {
        var never = Path.Combine(Path.GetTempPath(), "framereader-no-such-input.mkv");
        Assert.Throws<ArgumentException>(() => Remux.Copy(never, "out.mkv", new RemuxOptions { Start = TimeSpan.FromSeconds(-1) }));
        Assert.Throws<ArgumentException>(() => Remux.Copy(never, "out.mkv", new RemuxOptions { Start = TimeSpan.FromSeconds(2), End = TimeSpan.FromSeconds(2) }));
        Assert.Throws<ArgumentException>(() => Remux.Copy(never, "out.mkv", new RemuxOptions { End = TimeSpan.Zero }));
    }

    // DisplayRotation: ffmpeg's -display_rotation, with the input's own rotation replaced.
    [Theory]
    [InlineData(90)]
    [InlineData(-90)]
    [InlineData(180)]
    public void DisplayRotationIsFfmpegs(double degrees)
    {
        if (Libs is null)
            return;
        string dir = Directory.CreateTempSubdirectory("framereader-remux-").FullName;
        try
        {
            string input = Path.Combine(dir, "in.mp4"), expected = Path.Combine(dir, "expected.mp4"), actual = Path.Combine(dir, "out.mp4");
            Ffmpeg(["-v", "error", "-y", .. Make.Split(' '), "-map", "0", "-c:v", "mpeg4", "-metadata:s:v", "rotate=0", input]);
            string turned = Path.Combine(dir, "turned.mp4");
            Ffmpeg("-v", "error", "-y", "-display_rotation", "45", "-i", input, "-c", "copy", turned);
            Ffmpeg("-v", "error", "-y", "-display_rotation", degrees.ToString(System.Globalization.CultureInfo.InvariantCulture), "-i", turned, "-c", "copy", "-fflags", "+bitexact", expected);
            Remux.Copy(turned, actual, new RemuxOptions { DisplayRotation = degrees, Bitexact = true });
            Assert.Equal(File.ReadAllBytes(expected), File.ReadAllBytes(actual));
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    // DASH (issue #171): fMP4 segments and a static MPD from stream copy, every file ffmpeg's, with muxer options as
    // ffmpeg's output options. And an .mp4 with movflags=+faststart.
    [Fact]
    public void MuxerOptionsAsFfmpegsOutputOptions()
    {
        if (Libs is null)
            return;
        string dir = Directory.CreateTempSubdirectory("framereader-remux-").FullName;
        try
        {
            string input = Path.Combine(dir, "in.mp4");
            Ffmpeg(["-v", "error", "-y", .. Make.Split(' '), "-map", "0", "-map", "1", "-c:v", "mpeg4", "-g", "12", "-c:a", "aac", input]);

            var dash = new Dictionary<string, string>
            {
                ["seg_duration"] = "1",
                ["use_template"] = "1",
                ["use_timeline"] = "0",
                ["init_seg_name"] = "init-$RepresentationID$.mp4",
                ["media_seg_name"] = "chunk-$RepresentationID$-$Number%05d$.m4s",
                ["adaptation_sets"] = "id=0,streams=v id=1,streams=a",
            };
            string want = Directory.CreateDirectory(Path.Combine(dir, "ffmpeg")).FullName, got = Directory.CreateDirectory(Path.Combine(dir, "ours")).FullName;
            Ffmpeg(["-v", "error", "-y", "-i", input, "-map", "0", "-c", "copy", "-fflags", "+bitexact", "-f", "dash",
                .. dash.SelectMany(o => new[] { "-" + o.Key, o.Value }), Path.Combine(want, "manifest.mpd").Replace('\\', '/')]); // ffmpeg needs '/' (ours: either)
            Remux.Copy(input, Path.Combine(got, "manifest.mpd"), new RemuxOptions { Container = "dash", MuxerOptions = dash, Bitexact = true });
            string[] names = [.. Directory.GetFiles(want).Select(f => Path.GetFileName(f)).Order()];
            Assert.Equal(names, Directory.GetFiles(got).Select(f => Path.GetFileName(f)).Order());
            Assert.Contains("init-0.mp4", names);
            Assert.Contains("chunk-1-00003.m4s", names);
            foreach (string name in names)
                Assert.True(File.ReadAllBytes(Path.Combine(want, name)).AsSpan().SequenceEqual(File.ReadAllBytes(Path.Combine(got, name))), name);

            string expected = Path.Combine(dir, "expected-fast.mp4"), actual = Path.Combine(dir, "fast.mp4");
            Ffmpeg("-v", "error", "-y", "-i", input, "-map", "0", "-c", "copy", "-fflags", "+bitexact", "-movflags", "+faststart", expected);
            Remux.Copy(input, actual, new RemuxOptions { Bitexact = true, MuxerOptions = new Dictionary<string, string> { ["movflags"] = "+faststart" } });
            Assert.Equal(File.ReadAllBytes(expected), File.ReadAllBytes(actual));

            Assert.Throws<ArgumentException>(() => Remux.Copy(input,
                Path.Combine(dir, "x.mp4"),
                new RemuxOptions { MuxerOptions = new Dictionary<string, string> { ["no_such_option"] = "1" } }));
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    // CENC (issue #171): FFmpeg's mp4 muxer encrypts, byte for byte ffmpeg's -encryption_* output, for DASH segments and a
    // plain .mp4. Widevine adds the pssh box (pssh-box.py's; CI checks against it with FRAMEREADER_WIDEVINE_PSSH) to each
    // init segment, which is otherwise ffmpeg's, and ContentProtection to the MPD; ffmpeg decrypts it back to the input.
    [Fact]
    public void EncryptedAsFfmpegWithWidevineSignalling()
    {
        if (Libs is null)
            return;
        const string Key = "00112233445566778899aabbccddeeff", KeyId = "a1b2c3d4e5f60718293a4b5c6d7e8f90";
        string dir = Directory.CreateTempSubdirectory("framereader-remux-").FullName;
        try
        {
            string input = Path.Combine(dir, "in.mp4");
            Ffmpeg(["-v", "error", "-y", .. Make.Split(' '), "-map", "0", "-map", "1", "-c:v", "libx264", "-g", "25", "-pix_fmt", "yuv420p", "-c:a", "aac", input]);
            var dash = new Dictionary<string, string>
            {
                ["seg_duration"] = "1",
                ["use_template"] = "1",
                ["use_timeline"] = "0",
                ["init_seg_name"] = "init-$RepresentationID$.mp4",
                ["media_seg_name"] = "chunk-$RepresentationID$-$Number%05d$.m4s",
                ["adaptation_sets"] = "id=0,streams=v id=1,streams=a",
            };
            var cenc = new EncryptionOptions { KeyId = KeyId, Key = Key };
            string want = Directory.CreateDirectory(Path.Combine(dir, "ffmpeg")).FullName;
            Ffmpeg(["-v", "error", "-y", "-i", input, "-map", "0", "-c", "copy", "-fflags", "+bitexact", "-f", "dash",
                .. dash.SelectMany(o => new[] { "-" + o.Key, o.Value }),
                "-format_options", $"encryption_scheme=cenc-aes-ctr:encryption_key={Key}:encryption_kid={KeyId}",
                Path.Combine(want, "manifest.mpd").Replace('\\', '/')]);
            string[] names = [.. Directory.GetFiles(want).Select(f => Path.GetFileName(f)).Order()];

            string plain = Directory.CreateDirectory(Path.Combine(dir, "plain")).FullName;
            Remux.Copy(input, Path.Combine(plain, "manifest.mpd"), new RemuxOptions { Container = "dash", MuxerOptions = dash, Encryption = cenc, Bitexact = true });
            foreach (string name in names)
                Assert.True(File.ReadAllBytes(Path.Combine(want, name)).AsSpan().SequenceEqual(File.ReadAllBytes(Path.Combine(plain, name))), name);

            string wv = Directory.CreateDirectory(Path.Combine(dir, "widevine")).FullName;
            Remux.Copy(input, Path.Combine(wv, "manifest.mpd"), new RemuxOptions { Container = "dash", MuxerOptions = dash, Encryption = cenc with { Widevine = true }, Bitexact = true });
            Assert.Equal(names, Directory.GetFiles(wv).Select(f => Path.GetFileName(f)).Order());

            // pssh: version 0, Widevine's system ID, WidevinePsshData with the key ID (field 2)
            byte[] pssh = Convert.FromHexString("000000327073736800000000edef8ba979d64acea3c827dcd51d21ed000000121210" + KeyId);
            if (Environment.GetEnvironmentVariable("FRAMEREADER_WIDEVINE_PSSH") is { Length: > 0 } fromPsshBox)
                Assert.Equal(Convert.FromBase64String(fromPsshBox.Trim()), pssh);
            foreach (string name in names.Where(n => n.StartsWith("init-", StringComparison.Ordinal)))
            {
                byte[] ffmpegs = File.ReadAllBytes(Path.Combine(want, name)), ours = File.ReadAllBytes(Path.Combine(wv, name));
                int moov = ffmpegs.AsSpan().IndexOf("moov"u8) - 4, moovEnd = moov + System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(ffmpegs.AsSpan(moov));
                byte[] expected = [.. ffmpegs.AsSpan(0, moovEnd), .. pssh, .. ffmpegs.AsSpan(moovEnd)];
                System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(expected.AsSpan(moov), moovEnd - moov + pssh.Length);
                Assert.True(expected.AsSpan().SequenceEqual(ours), name);
            }

            foreach (string name in names.Where(n => n.EndsWith(".m4s", StringComparison.Ordinal)))
                Assert.True(File.ReadAllBytes(Path.Combine(want, name)).AsSpan().SequenceEqual(File.ReadAllBytes(Path.Combine(wv, name))), name);

            var mpd = System.Xml.Linq.XDocument.Load(Path.Combine(wv, "manifest.mpd"));
            System.Xml.Linq.XNamespace ns = "urn:mpeg:dash:schema:mpd:2011", cencNs = "urn:mpeg:cenc:2013";
            var sets = mpd.Descendants(ns + "AdaptationSet").ToList();
            Assert.Equal(2, sets.Count);
            foreach (var set in sets)
            {
                var protections = set.Elements(ns + "ContentProtection").ToList();
                Assert.Equal("urn:mpeg:dash:mp4protection:2011", protections[0].Attribute("schemeIdUri")?.Value);
                Assert.Equal("a1b2c3d4-e5f6-0718-293a-4b5c6d7e8f90", protections[0].Attribute(cencNs + "default_KID")?.Value);
                Assert.Equal("urn:uuid:edef8ba9-79d6-4ace-a3c8-27dcd51d21ed", protections[1].Attribute("schemeIdUri")?.Value);
                Assert.Equal(Convert.ToBase64String(pssh), protections[1].Element(cencNs + "pssh")?.Value);
            }

            // ffmpeg reads the Widevine stream with the key: the input's video and audio, frame for frame.
            foreach (var (id, kind) in new[] { ("0", "v"), ("1", "a") })
            {
                string joined = Path.Combine(dir, $"joined-{id}.mp4");
                File.WriteAllBytes(joined, [.. new[] { $"init-{id}.mp4" }.Concat(names.Where(n => n.StartsWith($"chunk-{id}-", StringComparison.Ordinal)))
                    .SelectMany(n => File.ReadAllBytes(Path.Combine(wv, n)))]);
                string Hashes(params string[] args)
                {
                    string md5 = Path.Combine(dir, "frames.md5");
                    Ffmpeg(["-v", "error", "-y", .. args, "-map", "0:" + kind, "-f", "framemd5", md5]);
                    return string.Join("\n", File.ReadAllLines(md5).Where(l => !l.StartsWith('#')).Select(l => l.Split(',')[^1]));
                }

                Assert.Equal(Hashes("-i", input), Hashes("-decryption_key", Key, "-i", joined));
            }

            // Issue #185: the DRM provider's WidevinePsshData (here key ID, provider "conax", content_id "content-0001"),
            // written unchanged: pssh-box.py --widevine-system-id --pssh-data's box (CI: FRAMEREADER_WIDEVINE_PSSH_FROM_DATA).
            byte[] conax = Convert.FromBase64String("EhChssPU5fYHGCk6S1xtfo+QGgVjb25heCIMY29udGVudC0wMDAx");
            byte[] conaxBox = Convert.FromBase64String("AAAAR3Bzc2gAAAAA7e+LqXnWSs6jyCfc1R0h7QAAACcSEKGyw9Tl9gcYKTpLXG1+j5AaBWNvbmF4Igxjb250ZW50LTAwMDE=");
            if (Environment.GetEnvironmentVariable("FRAMEREADER_WIDEVINE_PSSH_FROM_DATA") is { Length: > 0 } fromData)
                Assert.Equal(Convert.FromBase64String(fromData.Trim()), conaxBox);
            string given = Directory.CreateDirectory(Path.Combine(dir, "given")).FullName;
            Remux.Copy(input, Path.Combine(given, "manifest.mpd"), new RemuxOptions
            {
                Container = "dash",
                MuxerOptions = dash,
                Encryption = cenc with { Widevine = true, WidevinePsshData = conax },
                Bitexact = true,
            });
            foreach (string name in names.Where(n => n.StartsWith("init-", StringComparison.Ordinal)))
            {
                byte[] ffmpegs = File.ReadAllBytes(Path.Combine(want, name)), ours = File.ReadAllBytes(Path.Combine(given, name));
                Assert.Equal(ffmpegs.Length + conaxBox.Length, ours.Length);
                Assert.True(ours.AsSpan().IndexOf(conaxBox) > 0, name);
                Assert.True(ours.AsSpan().IndexOf(pssh) < 0, name); // not the key-ID box as well
            }

            Assert.Equal(2, File.ReadAllText(Path.Combine(given, "manifest.mpd")).Split("<cenc:pssh>" + Convert.ToBase64String(conaxBox) + "</cenc:pssh>").Length - 1);
            Assert.Throws<ArgumentException>(() => Remux.Copy(input, Path.Combine(dir, "x.mpd"), new RemuxOptions { Container = "dash", Encryption = cenc with { WidevinePsshData = conax } }));
            Assert.Throws<ArgumentException>(() => Remux.Copy(input, Path.Combine(dir, "x.mpd"), new RemuxOptions { Container = "dash", Encryption = cenc with { Widevine = true, WidevinePsshData = [] } }));

            string mp4 = Path.Combine(dir, "enc.mp4"), ffmpegMp4 = Path.Combine(dir, "expected-enc.mp4");
            Ffmpeg("-v",
                "error",
                "-y",
                "-i",
                input,
                "-map",
                "0",
                "-c",
                "copy",
                "-fflags",
                "+bitexact",
                "-encryption_scheme",
                "cenc-aes-ctr",
                "-encryption_key",
                Key,
                "-encryption_kid",
                KeyId,
                ffmpegMp4);
            Remux.Copy(input, mp4, new RemuxOptions { Encryption = cenc, Bitexact = true });
            Assert.Equal(File.ReadAllBytes(ffmpegMp4), File.ReadAllBytes(mp4));

            Assert.Throws<ArgumentException>(() => Remux.Copy(input, Path.Combine(dir, "x.mp4"), new RemuxOptions { Encryption = cenc with { Widevine = true } }));
            Assert.Throws<ArgumentException>(() => Remux.Copy(input, Path.Combine(dir, "x.mp4"), new RemuxOptions { Encryption = cenc with { Key = "0011" } }));
            Assert.Throws<ArgumentException>(() => Remux.Copy(input, Path.Combine(dir, "x.mp4"), new RemuxOptions { Encryption = cenc with { KeyId = new string('g', 32) } }));
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    // Issue #191: Shaka Packager's layout, $ContentType$ in the segment names (video/, audio/), folders created. The files
    // are ffmpeg's with $RepresentationID$ names (0/, 1/) and the MPD ffmpeg's with those template paths.
    [Fact]
    public void DashSegmentsNamedByContentType()
    {
        if (Libs is null)
            return;
        string dir = Directory.CreateTempSubdirectory("framereader-remux-").FullName;
        try
        {
            string input = Path.Combine(dir, "in.mkv");
            Ffmpeg(["-v", "error", "-y", .. Make.Split(' '), "-map", "0", "-map", "1", "-map", "2", "-c:v", "mpeg4", "-g", "12", "-c:a", "aac", input]);
            Dictionary<string, string> Names(string folder) => new()
            {
                ["seg_duration"] = "1",
                ["use_template"] = "1",
                ["use_timeline"] = "0",
                ["init_seg_name"] = folder + "/init.mp4",
                ["media_seg_name"] = folder + "/$Number$.m4s",
                ["adaptation_sets"] = "id=0,streams=v id=1,streams=a",
            };

            string want = Directory.CreateDirectory(Path.Combine(dir, "ffmpeg")).FullName;
            Directory.CreateDirectory(Path.Combine(want, "0"));
            Directory.CreateDirectory(Path.Combine(want, "1"));
            Ffmpeg(["-v", "error", "-y", "-i", input, "-map", "0:0", "-map", "0:1", "-c", "copy", "-fflags", "+bitexact", "-f", "dash",
                .. Names("$RepresentationID$").SelectMany(o => new[] { "-" + o.Key, o.Value }), Path.Combine(want, "stream.mpd").Replace('\\', '/')]);
            string got = Directory.CreateDirectory(Path.Combine(dir, "ours")).FullName;
            Remux.Copy(input, Path.Combine(got, "stream.mpd"), new RemuxOptions
            {
                Container = "dash",
                StreamIndices = [0, 1],
                MuxerOptions = Names("$ContentType$"),
                Bitexact = true,
            });

            foreach (var (id, type) in new[] { ("0", "video"), ("1", "audio") })
            {
                string[] files = [.. Directory.GetFiles(Path.Combine(want, id)).Select(f => Path.GetFileName(f)).Order()];
                Assert.Contains("init.mp4", files);
                Assert.Equal(files, Directory.GetFiles(Path.Combine(got, type)).Select(f => Path.GetFileName(f)).Order());
                foreach (string f in files)
                    Assert.True(File.ReadAllBytes(Path.Combine(want, id, f)).AsSpan().SequenceEqual(File.ReadAllBytes(Path.Combine(got, type, f))), $"{type}/{f}");
            }

            Assert.Equal(["stream.mpd"], Directory.GetFiles(got).Select(f => Path.GetFileName(f)));
            string mpd = File.ReadAllText(Path.Combine(got, "stream.mpd"));
            Assert.Contains("initialization=\"video/init.mp4\" media=\"video/$Number$.m4s\"", mpd);
            Assert.Contains("initialization=\"audio/init.mp4\" media=\"audio/$Number$.m4s\"", mpd);
            Assert.Equal(File.ReadAllText(Path.Combine(want, "stream.mpd")), System.Text.RegularExpressions.Regex.Replace(mpd, "(initialization|media)=\"(video|audio)/", "$1=\"$$RepresentationID$$/"));

            // Two audio streams named alike: $RepresentationID$ has to tell them apart.
            Assert.Throws<ArgumentException>(() => Remux.Copy(input,
                Path.Combine(dir, "x", "x.mpd"),
                new RemuxOptions { Container = "dash", MuxerOptions = Names("$ContentType$") }));
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    // Issue #717: MinBufferTime replaces the muxer's minBufferTime (twice the last whole segment) in the final MPD and
    // nothing else; null leaves the files ffmpeg's. Combinations that serve or delete the MPD while muxing are refused.
    [Fact]
    public void DashMinBufferTime()
    {
        if (Libs is null)
            return;
        string dir = Directory.CreateTempSubdirectory("framereader-remux-").FullName;
        try
        {
            string input = Path.Combine(dir, "in.mp4");
            Ffmpeg(["-v", "error", "-y", .. Make.Split(' '), "-map", "0", "-map", "1", "-c:v", "mpeg4", "-g", "12", "-c:a", "aac", input]);
            var dash = new Dictionary<string, string>
            {
                ["seg_duration"] = "1",
                ["use_template"] = "1",
                ["use_timeline"] = "0",
                ["adaptation_sets"] = "id=0,streams=v id=1,streams=a",
            };
            string want = Directory.CreateDirectory(Path.Combine(dir, "ffmpeg")).FullName;
            string plain = Directory.CreateDirectory(Path.Combine(dir, "plain")).FullName, set = Directory.CreateDirectory(Path.Combine(dir, "set")).FullName;
            Ffmpeg(["-v", "error", "-y", "-i", input, "-map", "0", "-c", "copy", "-fflags", "+bitexact", "-f", "dash",
                .. dash.SelectMany(o => new[] { "-" + o.Key, o.Value }), Path.Combine(want, "manifest.mpd").Replace('\\', '/')]);
            Remux.Copy(input, Path.Combine(plain, "manifest.mpd"), new RemuxOptions { Container = "dash", MuxerOptions = dash, Bitexact = true, MinBufferTime = null });
            Remux.Copy(input, Path.Combine(set, "manifest.mpd"), new RemuxOptions { Container = "dash", MuxerOptions = dash, Bitexact = true, MinBufferTime = TimeSpan.FromSeconds(2) });

            // Default: every file ffmpeg's, the MPD's minBufferTime the muxer's 2 x the last whole segment, 0.96 s
            // (keyframes every 12 frames at 25 fps), cut to tenths.
            string[] names = [.. Directory.GetFiles(want).Select(f => Path.GetFileName(f)).Order()];
            Assert.Equal(names, Directory.GetFiles(plain).Select(f => Path.GetFileName(f)).Order());
            Assert.Equal(names, Directory.GetFiles(set).Select(f => Path.GetFileName(f)).Order());
            foreach (string name in names)
                Assert.True(File.ReadAllBytes(Path.Combine(want, name)).AsSpan().SequenceEqual(File.ReadAllBytes(Path.Combine(plain, name))), name);
            string mpd = File.ReadAllText(Path.Combine(want, "manifest.mpd"));
            Assert.Contains("minBufferTime=\"PT1.9S\"", mpd);

            // Set: that attribute alone differs, and the MPD still parses.
            foreach (string name in names.Where(n => n != "manifest.mpd"))
                Assert.True(File.ReadAllBytes(Path.Combine(want, name)).AsSpan().SequenceEqual(File.ReadAllBytes(Path.Combine(set, name))), name);
            string changed = File.ReadAllText(Path.Combine(set, "manifest.mpd"));
            Assert.Equal(mpd.Replace("minBufferTime=\"PT1.9S\"", "minBufferTime=\"PT2.0S\"", StringComparison.Ordinal), changed);
            var root = System.Xml.Linq.XDocument.Load(Path.Combine(set, "manifest.mpd")).Root!;
            Assert.Equal("MPD", root.Name.LocalName);
            Assert.Equal("PT2.0S", root.Attribute("minBufferTime")?.Value);
            Assert.Equal(TimeSpan.FromSeconds(2), System.Xml.XmlConvert.ToTimeSpan(root.Attribute("minBufferTime")!.Value));

            string x = Path.Combine(dir, "x", "x.mpd");
            RemuxOptions With(string key, string value) => new()
            {
                Container = "dash",
                MinBufferTime = TimeSpan.FromSeconds(2),
                MuxerOptions = new Dictionary<string, string>(dash) { [key] = value },
            };
            foreach (var (key, value) in new[] { ("streaming", "1"), ("ldash", "true"), ("window_size", "3"), ("remove_at_exit", "on") })
                Assert.Contains(key, Assert.Throws<ArgumentException>(() => Remux.Copy(input, x, With(key, value))).Message);
            Assert.Throws<ArgumentOutOfRangeException>(() => Remux.Copy(input, x, new RemuxOptions { Container = "dash", MinBufferTime = TimeSpan.FromSeconds(-1) }));
            Assert.Throws<ArgumentException>(() => Remux.Copy(input, Path.Combine(dir, "x.mp4"), new RemuxOptions { MinBufferTime = TimeSpan.FromSeconds(2) }));
            Assert.Throws<ArgumentException>(() => Remux.Copy(input, "http://localhost:1/x.mpd", new RemuxOptions { Container = "dash", MinBufferTime = TimeSpan.FromSeconds(2) }));
            Assert.False(Directory.Exists(Path.Combine(dir, "x")));

            // Off, as FFmpeg reads a bool or int: the MPD is written and set.
            Remux.Copy(input, Path.Combine(set, "manifest.mpd"), With("streaming", "0"));
            Assert.Contains("minBufferTime=\"PT2.0S\"", File.ReadAllText(Path.Combine(set, "manifest.mpd")));
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Theory]
    [InlineData(2.0, "PT2.0S")]
    [InlineData(12.5, "PT12.5S")]
    [InlineData(0.125, "PT0.125S")]
    [InlineData(0, "PT0.0S")]
    [InlineData(90.5, "PT1M30.5S")]
    [InlineData(3600, "PT1H0M0.0S")]
    public void MinBufferTimeWrittenAsTheMuxerWritesDurations(double seconds, string expected) =>
        Assert.Equal(expected, FrameReader.DashMinBufferTime.Format(TimeSpan.FromSeconds(seconds)));
}
