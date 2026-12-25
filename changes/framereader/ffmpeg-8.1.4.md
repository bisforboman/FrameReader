### Fixed

- `FrameReader.Native.<rid>`: FFmpeg 8.1.4 (from 8.1.3), with the fixes for the high-severity CVEs that reach our build:
  - CVE-2026-125241: a crafted FLIC (.fli, .flc) file could write past the end of a frame.
  - CVE-2026-125239: a crafted HEVC file could write past a buffer with `HardwareDecoding` on Windows.
  - CVE-2026-107696: an RTSP server could redirect a reader forever.
  - CVE-2026-135709: writing an Ogg file could corrupt memory when an allocation failed.
- `FrameReader.Native.<rid>`: dav1d 1.5.5 (from 1.5.4) and, on Linux, OpenSSL 3.5.10 (from 3.5.9).
- On ARM, the last column of a 4:2:0 frame of odd width and even height was black when read as `Bgr24` at its own size
  (FFmpeg's fix, in 8.1.4).
- Two results change with FFmpeg 8.1.4, as ffmpeg's own do: `Remux.Copy` writes an MP4 with MPEG-2 video or MP2 audio
  without the extra codec data players don't need, and `ImageFilterOptions.MaxWidth` so small that the height rounds to
  0 fails instead of keeping the input's height.
