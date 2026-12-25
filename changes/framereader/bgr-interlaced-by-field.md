### New

- `BgrConverter.InterlacedByField`: frames flagged interlaced are converted field by field, the bytes ffmpeg's
  `scale=interl=-1` gives, and OpenCV with FFmpeg 9 (opencv-python 5.1). Only 4:2:0's chroma differs from the default
  (as progressive frames), unless the frame is also scaled. Whole frames and `Convert(rows, …)`.
