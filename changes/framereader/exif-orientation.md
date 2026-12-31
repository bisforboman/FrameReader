### Fixed

- A picture with a display matrix of its own (a JPEG's Exif orientation, as phones write it; an H.264 or HEVC stream's
  display orientation SEI) is turned as ffmpeg's autorotate turns it. `FrameDecoder` and `VideoFrameReader` read the
  matrix from the stream only, so such pictures came as coded. As with a video's rotation, a quarter turn of 4:2:2 and
  deinterlacing a turned picture are refused with a `FrameReaderException`; `Autorotate = false` still gives the frames as
  coded.
- `ImageEncoder`: the PNG of a turned frame with Exif data no longer says it is still to be turned, which made viewers
  turn it twice.
