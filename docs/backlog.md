# Backlog

What FrameReader does next, in priority order. Three sections: **Next** (open work, the first row first),
**Waiting** (rows that wait on the owner or an outside event) and **Maybe** (ideas not committed to). Update a status
when work starts or lands; add an item when a gap turns up, with why it matters. A row moves to
[backlog-done.md](backlog-done.md) when it is Done, Dropped or Won't do. Design questions go to
[decisions/](decisions/).

Status: **Open**, **In progress**, **Maybe**; finished rows (in backlog-done.md): **Released** (on nuget.org),
**Done** (on `main`, in the next release), **Dropped**, **Won't do**.

## Next

- The two medium CVEs that reach our build and FFmpeg 8.1.4 doesn't fix: CVE-2026-125224 (a Vorbis stream with invalid extradata is parsed again for every packet, using up CPU) and CVE-2026-125243 (a 16-bit JPEG-LS image with line interleaving gives leftover memory as picture)
  - Why: SECURITY.md gives 90 days from upstream's fix: 2027-02-01 for 125243 (60bc31fcf6, 2026-11-03, in no FFmpeg release on 2026-12-27) and 2027-02-03 for 125224 (90f5e61a1d, 2026-11-05, in 9.0.3 and 9.1). The owner, 2026-12-27: move to FFmpeg 8.1.5 if it's out with both by mid-January, else patch our build (a rebuild of every platform, and a release)
  - Status: Open; decide by 2027-01-15

- dav1d 1.6.0 in the native build (issue #95), in the same rebuild as the two CVEs above
  - Why: the build pins dav1d 1.5.5 (tools/native/build-ffmpeg.sh); upstream.yml opened #95 for 1.6.0. Any edit to build-ffmpeg.sh rebuilds every platform's FFmpeg, and a change to the native build is a release, so one rebuild and one release carry both (the owner, 2026-12-30). Checked by the AV1 tests against ffmpeg's frames
  - Status: Open

- Move to FFmpeg 9's libraries (FFmpeg.AutoGen 9, Native packages on 9.0.x)
  - Why: it waited for opencv-python's Linux wheels to bundle FFmpeg 9, since ShotDetector's scenedetect parity needs OpenCV's FFmpeg (the owner, 2026-10-14); 5.1.0.95 (2026-11-17) does (libavcodec 63). The NVD gives 9.0 as the fix for some CVEs listed against 8.1. It drops system FFmpeg 8 in-process, so how, and as which version, is the owner's decision first. ShotDetector's backlog has the same row
  - Status: Open

- native_cves.py: a checked-in list of CVEs judged not to reach our build, each with its reason, which the weekly check shows apart and files no issue for
  - Why: most FFmpeg CVEs are in filters, encoders and hardware paths our build leaves out, or need a 32-bit or big-endian machine; without a record each is judged again, and they fill the 10 issues a run that ones that do reach us need. The 2026-12-27 triage left 16 high or critical ones with no issue for its next runs to file: six fixed in 8.1.4 (CVE-2026-135737 to 135740, 135742, 135743; the NVD's range doesn't say so) and ten in filters we don't build (CVE-2026-151019, 151021, 151025, 151029, 151034 to 151036, 151040 to 151042)
  - Status: Open

- The tape splitter: .dv recordings from a .dv capture with FrameReader.Native's `dv` muxer
  - Why: the native build has the raw `dv` muxer since the rebuild with zlib 1.4 (#22), released in 2.27.0 (2026-11-22), but examples/TapeSplitter's README, `TapeScan`'s doc comment and its test still say it has none and send a .dv capture's recordings into AVI (`--as avi`). Say .dv works, and test `--write` of a DV capture as .dv against ffmpeg's files. Left out of #22 because issue #23's session was editing the splitter then
  - Status: Open

- The mutation entries for FrameReader's quirks: Invoke-Mutations.ps1 and the entries of ShotDetector's tools/mutation/mutations.psd1 whose Project is tests/FrameReader.Tests, with a workflow
  - Why: each reproduced ffmpeg quirk keeps a test that fails when its guard is broken; in ShotDetector's repository those entries no longer find their files
  - Status: Open

- Windows and macOS: the tests on CI's Windows and macOS runners, informational, as ShotDetector's parity-os.yml ran them
  - Why: only Linux (x64, ARM, musl) runs the tests here; the Windows struct-layout gotcha (src/FrameReader/CLAUDE.md) shows platform-only bugs exist
  - Status: Open

- The approximate speed options in the README: `CodecOptions` `skip_loop_filter` = `all` (ffmpeg's `-skip_loop_filter all` before `-i`) next to `FrameDecoderOptions`' keyframes only, with a test that the frames equal ffmpeg's with the same option
  - Why: `CodecOptions` already passes any decoder option, so analysis that can take a slightly different picture (motion, cuts, thumbnails) can decode H.264 and HEVC faster today, but nothing says so; a test keeps it the same as the command line, as the rest is
  - Status: Open

- Wider output formats: `Gray16`, `Rgb48` and planar 32-bit float RGB (ffmpeg's `format=gray16le`, `rgb48le`, `gbrpf32le`) as `FrameFormat`s, checked byte for byte against `-f rawvideo`
  - Why: every `FrameFormat` is 8-bit, so a 10-bit ProRes or HDR source loses its low bits before the caller sees it, and ML input (the library's design doc names it) converts each 8-bit frame to float again in managed code
  - Status: Open

- A read-once Stream of a moov-last MP4: fail with `FrameReaderException` (`InvalidInput`) where ffmpeg fails, instead of giving no frames
  - Why: since #11 a seekable Stream opens it, but one that can't seek (a network or request stream) still ends without a frame and without an error once the mdat is past the 64 KB buffer, where `ffmpeg -i -` fails (`partial file`, then no stream to read); a silent empty read looks like an empty video
  - Status: Open

- `FrameDecoder.CanReadAgain` for seekable Streams
  - Why: it's false for every Stream (`_io == null`), so `VideoFrameReader`'s look-ahead (`TryReadForwardTo`, `ReadAt`) skips ahead less on a FileStream or MemoryStream than on the same file's path, though since #11 such a stream seeks as the file does; needs the look-ahead's tests run on a seekable Stream too
  - Status: Open

## Waiting

- The owner files the FFmpeg yadif report (docs/ffmpeg-yadif-16bit-report.md)
  - Why: FFmpeg 8.1's x86 yadif at 9-16 bits races between slice threads, so every run gives another picture; FrameReader runs it on one thread there, which a fix upstream would make unneeded. A public post from the owner's account: theirs to file, never a session's
  - Status: Waiting (on the owner)

- The owner files the x264 AVX-512 report with VideoLAN
  - Why: CI's VideoWriter step needs DOTNET_TieredCompilation=0 because x264's AVX-512 code and .NET's tiered JIT differ about 1 run in 250 (docs/decisions/2026-10-10-videowriter-s-rare-ci-mismatch.md). A public post from the owner's account
  - Status: Waiting (on the owner)

## Maybe

- The tape splitter: a measure for analogue noise ("snow"), so a tape's unrecorded stretches count as gaps
  - Why: a VHS tape's unrecorded stretches show noise, not black or blue, and none of the detectors finds it (issue #23). No FFmpeg filter names it, so it would be FrameReader's own figure, outside the promise that every figure is checked against ffmpeg: the owner decides whether to make one (docs/decisions/2026-11-09-tape-splitter-example.md); not approved on 2026-11-15, when issue #23 closed with this row left (docs/decisions/2026-11-15-tape-splitter-cut-rules.md)
  - Status: Maybe

- Segment decoders inside `ReadAhead`: several decoders on different parts of the file
  - Why: ffmpeg caps frame threads at 16, so above that cores sit idle; issue #566's own run with 4 `ReadAt` readers shows the gain. Pays only above ~16 cores
  - Status: Maybe

- release.yml: a run waiting for approval and the pushes after it
  - Why: GitHub keeps one pending run per concurrency group and cancels the older pending one, whatever it would have released (2026-11-06, in ShotDetector's repository). The skip guard makes a lost version fail the next run, but a run that sits in approval for days could leave the queue
  - Status: Maybe

- swscale's slice threads in VideoFrameReader's and BgrConverter's conversion, opt-in or for the format pairs a stress test clears
  - Why: a scaled read (1080p to 1280x720 bicubic) runs swscale on one thread, which then costs more than the 4-thread decode; ReadPaths' scaled read takes about twice the plain one. But scale's slice threads varied ffmpeg's converted frames run to run on CI (1 run in 8, Encoding.cs and ImageEncoder.cs keep one thread), so it needs many runs per format pair on CI's runners first (docs/decisions/2026-11-07-performance-work.md)
  - Status: Maybe

- A buffer pool (`av_buffer_pool_init`) for FrameDecoder's row-deinterlaced and hardware-copied frames
  - Why: when the output isn't writable (a held frame: `ReadAhead`, `TakeFrame`), each frame gets a fresh `av_frame_get_buffer`, a malloc of the whole frame with its page faults (FrameDecoder.cs, the row deinterlacer and `FromHardware`); the rotation row covers `Orient`'s (docs/decisions/2026-11-07-performance-work.md)
  - Status: Maybe

- Packed output without the extra copy: Yuv420p, packed RGB whose rows swscale pads, and same-size Gray8
  - Why: VideoFrameReader hands out `_out`'s buffer only when its stride is the packed width; otherwise it packs every frame with `av_image_copy_to_buffer` into a managed array made once per reader (6 MB, on the large object heap, for 1080x1920 Bgr24). That is every Yuv420p read, and packed RGB of widths whose rows `av_frame_get_buffer` pads: a 1080-wide Bgr24 row is 3240 bytes, so a rotated 1920x1080 video copies each frame (the rotation session found it, 2026-11-07). An output frame with the packed stride where swscale's alignment allows it, or one contiguous buffer for Yuv420p's planes, saves a frame's copy (about 0.3 ms at 1080p); Gray8 from 8-bit limited-range YUV at the same size is the Y plane (docs/decisions/2026-11-07-performance-work.md)
  - Status: Maybe

- ReadAhead's handoff: pulse only when the other side waits, spin briefly before `Monitor.Wait`
  - Why: each frame takes the lock twice and pulses both sides with no waiter, a context switch per frame at depths 1 and 2; microseconds a frame (docs/decisions/2026-11-07-performance-work.md)
  - Status: Maybe

- ReadAhead's convert-ahead with `FrameRate`: the decoding thread runs the fps filter and converts its frames too
  - Why: since 4f6e020 the decoding thread converts the frames it reads ahead only for `TryRead` without `FrameRate`; with it, `TryReadFps` feeds the fps filter and converts on the caller's thread, so a sampled read (thumbnails, `-vf fps=1`) keeps the conversion's cost there. The fps graph would move to the decoding thread, and frames the filter would still be dropped before converting; the same bytes, as each thread has its own swscale context with the same settings
  - Status: Maybe

- The picture meters at 9-16 bits and one fused InterlaceDetector pass
  - Why: PictureMeter's `Luma16`, the wide `ChromaOutOfRange`, `RowSum` and `ColumnSums` are scalar (10-bit ProRes and HDR deliveries; many times the 8-bit cost in PictureMeasures); InterlaceDetector reads each row's neighbours several times and runs a `Parallel.For` per plane. Integers, so the same results (docs/decisions/2026-11-07-performance-work.md)
  - Status: Maybe

- LoudnessMeter's K-weighting with its state in locals or channel lanes, and one sample-peak pass
  - Why: the biquad state lives in arrays, and the sample peak is scanned in `Add`, in `TruePeakMeter.Add` and per block; each channel's order kept, no FMA, so the same doubles; maybe 1.5-2x (docs/decisions/2026-11-07-performance-work.md)
  - Status: Maybe

- AudioFilter's output nobody reads: Loudness drains its graph without the `aformat` tail, the copy and the metadata strings
  - Why: `Loudness.Measure` converts ebur128's doubles to floats, copies every frame and turns its metadata into strings, then drops them; ebur128's figures don't depend on what follows it. AudioAnalysis's loudness drains without the copy and the strings since `AudioFilter.Drain` (2026-11-07); both keep the `aformat` tail (docs/decisions/2026-11-07-performance-work.md)
  - Status: Maybe

- The 8-bit picture meters' leftovers: Luma8 and BlackPixels on Vector256, ContentLines from Luma8's row sums, ConstantColourDetector's flat frames histogrammed once, InterlaceDetector holding frame references instead of copies
  - Why: each reads the frame or a part of it again, or at half the width AVX2 gives; integers, so the same results. Small gains each (docs/decisions/2026-11-07-performance-work.md)
  - Status: Maybe

- The small per-frame allocations on the video path: `Take()` without ReadAhead references a taken frame (two references for one), the fps feed frame, `NextRows`' `av_frame_alloc`, `LeftOut`'s closures, `Convert`'s `av_frame_ref` (which copies side data)
  - Why: negligible next to decoding, but each is a malloc or a GC object a frame; trivial fixes, the same frames (docs/decisions/2026-11-07-performance-work.md)
  - Status: Maybe

- Vectorised start-code scans in UnreferencedPackets (Annex B, MPEG-1/2, MPEG-4 Part 2, DivX)
  - Why: they look for `00 00 01` one byte at a time, also on keyframes after the target (`Skips` reads their parameter sets); `IndexOf` on a span would be several times faster. Only decides what to skip, so the same frames; about 1-2% of a read in MPEG-TS and MPEG-1/2/4 (docs/decisions/2026-11-07-performance-work.md)
  - Status: Maybe

- The small audio loops: WaveformBuilder's conversion, mean and min/max on vectors; ReferenceToneFinder's Goertzel state and ChannelMeter's sums in locals or channel lanes; SilenceFinder's search for the next loud sample as a vector search; SpectralStats fed the decoded planar frame when the reader neither resamples nor remixes
  - Why: per-sample scalar code and loads and stores through arrays; each channel's order kept (and NaN, saturation and integer division as the scalar code has them), so the same results. Low gain: tone stops at its search duration, and SpectralStats' FFT dominates (docs/decisions/2026-11-07-performance-work.md)
  - Status: Maybe

- Hardware decoding: several frames in flight (decode on the GPU while the previous frame copies back), and GPU decoders beyond Windows (VAAPI on Linux, VideoToolbox on macOS)
  - Why: on Windows each frame waits for the GPU and its copy, so D3D11VA is slower in wall time than software decoding (FrameDecoderOptions.HardwareDecoding); overlapping them could make it pay where CPU is short. Other platforms need the native build with libva or VideoToolbox (licences, `--disable-autodetect`), and whether frames equal software decoding depends on each GPU's decoder, so it stays opt-in. Not measured (docs/decisions/2026-11-07-performance-work.md)
  - Status: Maybe

- The native build with link-time optimisation (`--enable-lto`, and for zlib, dav1d, LAME and libwebp)
  - Why: may shave a little off FFmpeg's C code (its hot loops are assembly already); not measured. Any edit to tools/native/build-ffmpeg.sh rebuilds every platform's FFmpeg, so it waits for a rebuild that's needed anyway (the one for the `dv` muxer, #22, went without it), and needs its own before-and-after run of frame-reader-bench.yml (docs/decisions/2026-11-07-performance-work.md)
  - Status: Maybe

- HDR to SDR: zimg in the native build, with the `zscale` and `tonemap` filters, and a `VideoFrameReaderOptions` option that tone-maps as `-vf zscale=t=linear,tonemap=...,zscale=t=bt709` does
  - Why: HDR (PQ, HLG) phone and streaming video converted to Bgr24 probably reads washed out today (not checked): swscale doesn't tone-map, and the build has only `scale` among the video filters. zimg is a new linked library (its licence in THIRD-PARTY-NOTICES.md), and any edit to tools/native/build-ffmpeg.sh rebuilds every platform's FFmpeg, so it waits for a rebuild that's needed anyway (the one for the `dv` muxer, #22, went without it)
  - Status: Maybe

- A performance check on pull requests: a short ReadPaths run timed against `ffmpeg -f null` in the same job, as an annotation when the ratio worsens, not a failing check
  - Why: frame-reader-bench.yml runs weekly, so a slower path shows only after it merged; the ratio to ffmpeg in one job evens out how fast the runner is, though shared runners are noisy, so it informs rather than gates
  - Status: Maybe

- release.yml opens the API baseline pull request itself, instead of a reminder issue
  - Why: the reminders are easy to miss: 2.27.0's and 2.28.0's (#34, #90) were still open when 2.29.0 was out, with `FrameReaderApiBaselineVersion` at 2.26.0, so packing didn't check the API added since. A pull request opened with the workflow's own token doesn't start CI, so it needs a way round that
  - Status: Maybe
