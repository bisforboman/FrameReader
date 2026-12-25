### New

- `FrameDecoder.Interlaced` and `TopFieldFirst`, and the same on `DecodedFrame`: each frame's own field flags (ffprobe's
  `interlaced_frame` and `top_field_first`), for callers that convert its planes themselves as
  `BgrConverter.InterlacedByField` does.
