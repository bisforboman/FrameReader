# 4:2:2 photos with an Exif quarter turn are refused (2026-12-31)

PR #108 turns a picture by its own display matrix (a JPEG's Exif orientation, an H.264 SEI), which FrameReader ignored
before. A quarter turn of 4:2:2 can't stay 4:2:2: ffmpeg converts to 4:4:4 first, and FrameReader refuses it for videos.
Cameras write 4:2:2 JPEGs, so with the fix those photos would be refused too, where they came back unturned.

## Question

What should happen to a 4:2:2 photo whose Exif asks for a quarter turn?

## Choices

1. **Merge as is**: a `FrameReaderException`, as for videos; `Autorotate = false` reads it as coded. A backlog row for
   turning 4:2:2.
2. **Support 4:2:2 first**, as ffmpeg does it, for photos and videos.
3. **Keep them unturned**: nothing new throws, but the picture silently differs from ffmpeg's.

## Answer

**Merge as is** (the owner, 2026-12-31).
