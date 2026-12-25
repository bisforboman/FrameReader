using FFmpeg.AutoGen;

namespace FrameReader;

/// <summary>
/// A <see cref="FrameDecoder"/>'s current frame as packed BGR at its own size, the bytes ffmpeg's
/// <c>-vf scale,format=bgr24</c> gives (bicubic flag, the frame's colour matrix and range), and OpenCV's too. For speed,
/// only some rows can be converted (<see cref="Convert(ReadOnlySpan{int}, out int)"/>): the same converter on those
/// rows' slices, a fraction of the work. Interlaced frames: <see cref="InterlacedByField"/>.
/// Advanced: part of the low-level layer ShotDetector's exact pipelines use; the main API is VideoFrameReader, the audio
/// readers, the writers, Remux and MediaProbe.
/// </summary>
public sealed unsafe class BgrConverter : IDisposable
{
    readonly FrameDecoder? _d;
    AVFrame* _src;          // the frame being converted: the decoder's current one, or a DecodedFrame's
    bool _fromDecoder;      // _src is the decoder's, whose rows may be computed on demand
    AVFrame* _bgr;
    SwsContext* _toBgr;
    readonly SwsContext*[] _toRows = new SwsContext*[2]; // a whole frame's (or its top field's), and its bottom field's
    AVFrame* _srcField, _bgrField;                       // one field of _src and of _bgr: the same buffers, every second row

    /// <summary>
    /// Keep the first frame's size: a frame of another size (the stream changed resolution) is scaled to it in the same
    /// conversion (bicubic), as OpenCV does into its buffer; false (the default): each frame at its own size.
    /// </summary>
    public bool KeepFirstSize { get; init; }

    /// <summary>
    /// Convert every frame to this size: a frame of another size is scaled to it in the same conversion (bicubic), as
    /// OpenCV does into its buffer of the stream's size (from the stream's headers), whichever frame comes first (after
    /// a seek, a frame of another size can); null (the default): <see cref="KeepFirstSize"/> decides.
    /// </summary>
    public (int Width, int Height)? Size
    {
        get => _size;
        init
        {
            if (value is { } s && (s.Width <= 0 || s.Height <= 0))
                throw new ArgumentOutOfRangeException(nameof(value), $"The size must be positive: {s.Width}x{s.Height}.");
            _size = value;
        }
    }

    readonly (int Width, int Height)? _size;

    /// <summary>
    /// Convert a frame flagged interlaced field by field: each field on its own, its chroma from its own rows. It is what
    /// ffmpeg's <c>scale=interl=-1</c> gives, and OpenCV with FFmpeg 9 (opencv-python 5.1). Of the usual formats only
    /// 4:2:0 comes out differently, unless the frame is also scaled (<see cref="KeepFirstSize"/>, <see cref="Size"/>).
    /// False (the default): every frame as progressive, as ffmpeg's scale does unless told otherwise. Frames that aren't
    /// flagged interlaced (deinterlaced ones too) are the same either way.
    /// </summary>
    public bool InterlacedByField { get; init; }

    /// <summary>A converter of <paramref name="decoder"/>'s current frame.</summary>
    /// <param name="decoder">The decoder whose current frame is converted; not disposed with the converter.</param>
    public BgrConverter(FrameDecoder decoder) => _d = decoder;

    /// <summary>
    /// A converter of <see cref="DecodedFrame"/>s (<see cref="Convert(DecodedFrame, out int)"/>), tied to no decoder. One
    /// thread at a time: each thread converting frames needs its own.
    /// </summary>
    public BgrConverter()
    {
    }

    /// <summary>The whole <paramref name="frame"/> as BGR: the bytes <see cref="Convert(out int)"/> gives it as the decoder's current frame.</summary>
    /// <param name="frame">A frame from <see cref="FrameDecoder.TakeFrame"/>.</param>
    /// <param name="stride">Bytes from one row to the next (at least 3 x width).</param>
    /// <returns>Height x stride bytes, valid until the next conversion or <see cref="Dispose"/>.</returns>
    public ReadOnlySpan<byte> Convert(DecodedFrame frame, out int stride)
    {
        ArgumentNullException.ThrowIfNull(frame);
        _src = frame.Frame;
        _fromDecoder = false;
        return Whole(out stride);
    }

    /// <summary>
    /// Only the slices of <paramref name="frame"/> holding <paramref name="rows"/> converted, as
    /// <see cref="Convert(ReadOnlySpan{int}, out int)"/> converts the decoder's current frame.
    /// </summary>
    /// <param name="frame">A frame from <see cref="FrameDecoder.TakeFrame"/>.</param>
    /// <param name="rows">The rows wanted, ascending.</param>
    /// <param name="stride">Bytes from one row to the next.</param>
    /// <returns>Height x stride bytes, valid until the next conversion or <see cref="Dispose"/>.</returns>
    public ReadOnlySpan<byte> Convert(DecodedFrame frame, ReadOnlySpan<int> rows, out int stride)
    {
        ArgumentNullException.ThrowIfNull(frame);
        _src = frame.Frame;
        _fromDecoder = false;
        return Rows(rows, out stride);
    }

    /// <summary>The decoder's current frame, for the overloads that convert it.</summary>
    void FromDecoder()
    {
        if (_d == null)
            throw new InvalidOperationException("This converter has no decoder: pass a DecodedFrame.");
        _src = _d.Frame;
        _fromDecoder = true;
    }

    readonly (int W, int H, int Format, AVColorSpace Space, AVColorRange Range, AVChromaLocation Loc, bool Field)[] _rowsFor = new (int, int, int, AVColorSpace, AVColorRange, AVChromaLocation, bool)[2];

    /// <summary>The whole current frame as BGR, its rows <paramref name="stride"/> bytes apart.</summary>
    /// <param name="stride">Bytes from one row to the next (at least 3 x width).</param>
    /// <returns>Height x stride bytes, valid until the next conversion or <see cref="Dispose"/>.</returns>
    public ReadOnlySpan<byte> Convert(out int stride)
    {
        FromDecoder();
        return Whole(out stride);
    }

    ReadOnlySpan<byte> Whole(out int stride)
    {
        Prepare();
        if (_fromDecoder)
            _d!.EnsureRows(0, _src->height);
        int flags = SetInterlaced(ByField);
        try
        {
            Check(ffmpeg.sws_scale_frame(_toBgr, _bgr, _src), "convert");
        }
        finally
        {
            _src->flags = flags;
        }

        return Result(out stride);
    }

    /// <summary>
    /// Only the slices holding <paramref name="rows"/> converted; the other rows are left as they were (stale). Each
    /// converted row has exactly the bytes <see cref="Convert(out int)"/> gives it.
    /// </summary>
    /// <param name="rows">The rows wanted, ascending.</param>
    /// <param name="stride">Bytes from one row to the next.</param>
    /// <returns>Height x stride bytes, valid until the next conversion or <see cref="Dispose"/>.</returns>
    public ReadOnlySpan<byte> Convert(ReadOnlySpan<int> rows, out int stride)
    {
        FromDecoder();
        return Rows(rows, out stride);
    }

    ReadOnlySpan<byte> Rows(ReadOnlySpan<int> rows, out int stride)
    {
        Prepare();

        // Scaled to the first size (or Size): the rows wanted aren't the decoded frame's rows, so the whole frame.
        if (_bgr->width != _src->width || _bgr->height != _src->height)
            return Whole(out stride);

        // Deinterlacing row by row: only the rows that are read (a slice's other rows come out wrong, and nothing reads them).
        if (_fromDecoder && _d!.RowMode)
        {
            foreach (int r in rows)
                _d.MarkRows(r, r + 1);
            _d.ComputeRows();
        }

        bool byField = ByField;
        int flags = SetInterlaced(false); // the slice calls know nothing of fields: each is a frame of its own below
        try
        {
            if (byField)
            {
                Slices(FieldRows(rows, 0), 0, Field(ref _srcField, _src, 0), Field(ref _bgrField, _bgr, 0), field: true);
                Slices(FieldRows(rows, 1), 1, Field(ref _srcField, _src, 1), Field(ref _bgrField, _bgr, 1), field: true);
            }
            else
            {
                Slices(rows, 0, _src, _bgr, field: false);
            }
        }
        finally
        {
            _src->flags = flags;
            if (byField)
            {
                // The decoder's buffer isn't held until the next conversion.
                ffmpeg.av_frame_unref(_srcField);
                ffmpeg.av_frame_unref(_bgrField);
            }
        }

        return Result(out stride);
    }

    /// <summary>The slices of <paramref name="to"/> that hold <paramref name="rows"/>, converted from <paramref name="from"/> (frames, or one field of each).</summary>
    void Slices(ReadOnlySpan<int> rows, int parity, AVFrame* from, AVFrame* to, bool field)
    {
        if (rows.IsEmpty)
            return;
        var ctx = RowsContext(from, parity, field);
        Check(ffmpeg.sws_frame_start(ctx, to, from), "convert");
        try
        {
            Check(ffmpeg.sws_send_slice(ctx, 0, (uint)from->height), "convert");
            int align = (int)ffmpeg.sws_receive_slice_alignment(ctx), h = from->height;
            for (int i = 0; i < rows.Length;)
            {
                // Merge the aligned slices of consecutive wanted rows into one request.
                int start = rows[i] - rows[i] % align, end = Math.Min(start + align, h);
                while (++i < rows.Length && rows[i] < end + align)
                    end = Math.Min(rows[i] - rows[i] % align + align, h);
                Check(ffmpeg.sws_receive_slice(ctx, (uint)start, (uint)(end - start)), "convert");
            }
        }
        finally
        {
            ffmpeg.sws_frame_end(ctx);
        }
    }

    /// <summary>The wanted <paramref name="rows"/> of one field (0: the even rows, 1: the odd ones), as that field's rows.</summary>
    ReadOnlySpan<int> FieldRows(ReadOnlySpan<int> rows, int parity)
    {
        if (_fieldRows.Length < rows.Length)
            _fieldRows = new int[rows.Length];
        int n = 0;
        foreach (int r in rows)
        {
            if ((r & 1) == parity)
                _fieldRows[n++] = r >> 1;
        }

        return _fieldRows.AsSpan(0, n);
    }

    int[] _fieldRows = [];

    /// <summary>One field of <paramref name="frame"/> as a frame: its buffers, every second row, as libswscale's get_field takes it.</summary>
    static AVFrame* Field(ref AVFrame* field, AVFrame* frame, int parity)
    {
        if (field == null)
            field = ffmpeg.av_frame_alloc();
        ffmpeg.av_frame_unref(field);
        Check(ffmpeg.av_frame_ref(field, frame), "field");
        for (uint i = 0; i < 4; i++)
        {
            if (field->data[i] != null && parity == 1)
                field->data[i] += field->linesize[i];
            field->linesize[i] *= 2;
        }

        field->height = (frame->height + 1 - parity) >> 1;
        return field;
    }

    /// <summary>Whether the frame being converted is converted field by field.</summary>
    bool ByField => InterlacedByField && (_src->flags & ffmpeg.AV_FRAME_FLAG_INTERLACED) != 0;

    /// <summary>
    /// The frames flagged as the scale filter flags them: both interlaced (its interl=-1 on such a frame: swscale then
    /// converts field by field) or both progressive (its interl=0). swscale refuses to convert from one to the other.
    /// Returns the source's flags to put back, so the decoder's frame is left as it was.
    /// </summary>
    int SetInterlaced(bool interlaced)
    {
        int flags = _src->flags;
        if (interlaced)
        {
            _bgr->flags |= ffmpeg.AV_FRAME_FLAG_INTERLACED;
        }
        else
        {
            _src->flags &= ~ffmpeg.AV_FRAME_FLAG_INTERLACED;
            _bgr->flags &= ~ffmpeg.AV_FRAME_FLAG_INTERLACED;
        }

        return flags;
    }

    void Prepare()
    {
        if (_toBgr == null)
        {
            _toBgr = ffmpeg.sws_alloc_context();
            ffmpeg.av_opt_set_int(_toBgr, "sws_flags", (long)SwsFlags.SWS_BICUBIC, 0);
            _bgr = ffmpeg.av_frame_alloc();
        }

        var (w, h) = _size ?? (KeepFirstSize && _bgr->width > 0 ? (_bgr->width, _bgr->height) : (_src->width, _src->height));
        if (_bgr->width != w || _bgr->height != h)
        {
            ffmpeg.av_frame_unref(_bgr);
            _bgr->format = (int)AVPixelFormat.AV_PIX_FMT_BGR24;
            (_bgr->width, _bgr->height) = (w, h);
            Check(ffmpeg.av_frame_get_buffer(_bgr, 32), "frame buffer");
        }
    }

    ReadOnlySpan<byte> Result(out int stride)
    {
        stride = _bgr->linesize[0];
        return new ReadOnlySpan<byte>(_bgr->data[0], stride * _bgr->height);
    }

    /// <summary>
    /// A converter set up as sws_scale_frame sets itself up from the frame (bicubic flag, the colour matrix and
    /// range from its tags, the chroma samples' position from its chroma location, full-range RGB out), which the slice
    /// calls need beforehand; made again if those change. One for whole frames or top fields (<paramref name="parity"/>
    /// 0), one for bottom fields (1), whose chroma sits elsewhere.
    /// </summary>
    SwsContext* RowsContext(AVFrame* from, int parity, bool field)
    {
        var key = (from->width, from->height, from->format, from->colorspace, from->color_range, from->chroma_location, field);
        var made = _toRows[parity];
        if (made != null && _rowsFor[parity] == key)
            return made;
        if (made != null)
            ffmpeg.sws_freeContext(made);
        _toRows[parity] = null;
        var ctx = ffmpeg.sws_alloc_context();
        if (ctx == null)
            throw new FrameReaderException(FrameReaderError.DecodeFailed, "Can't set up the converter.");
        var (hPos, vPos) = ChromaPosition((AVPixelFormat)key.Item3, key.Item6, field ? parity : null);
        ffmpeg.av_opt_set_int(ctx, "srcw", key.Item1, 0);
        ffmpeg.av_opt_set_int(ctx, "srch", key.Item2, 0);
        ffmpeg.av_opt_set_int(ctx, "dstw", key.Item1, 0);
        ffmpeg.av_opt_set_int(ctx, "dsth", key.Item2, 0);
        ffmpeg.av_opt_set_pixel_fmt(ctx, "src_format", (AVPixelFormat)key.Item3, 0);
        ffmpeg.av_opt_set_pixel_fmt(ctx, "dst_format", AVPixelFormat.AV_PIX_FMT_BGR24, 0);
        ffmpeg.av_opt_set_int(ctx, "sws_flags", (long)SwsFlags.SWS_BICUBIC, 0);
        ffmpeg.av_opt_set_int(ctx, "src_h_chr_pos", hPos, 0);
        ffmpeg.av_opt_set_int(ctx, "src_v_chr_pos", vPos, 0);
        if (ffmpeg.sws_init_context(ctx, null, null) < 0)
        {
            ffmpeg.sws_freeContext(ctx);
            throw new FrameReaderException(FrameReaderError.DecodeFailed, "Can't set up the converter.");
        }

        int* coefficients = ffmpeg.sws_getCoefficients((int)key.Item4);
        var table = default(int_array4);
        for (uint i = 0; i < 4; i++)
            table[i] = coefficients[i];
        var rgb = table; // the output's table is unused for RGB
        int fullRange = key.Item5 == AVColorRange.AVCOL_RANGE_JPEG ? 1 : 0;
        _toRows[parity] = ctx;
        Check(ffmpeg.sws_setColorspaceDetails(ctx, in table, fullRange, in rgb, 1, 0, 1 << 16, 1 << 16), "colour details");
        _rowsFor[parity] = key;
        return ctx;
    }

    /// <summary>
    /// The source chroma position sws_scale_frame derives from a frame's chroma location (libswscale's
    /// get_chroma_pos): center when unspecified, scaled to the subsampling grid, -513 (none) along an axis that isn't
    /// subsampled. h264 and HEVC mark 4:2:0 left-sited, so for 10-bit video (whose conversion interpolates chroma) this
    /// is what makes OpenCV's frames. A field's (<paramref name="field"/> 0: top, 1: bottom): its rows are twice as far
    /// apart, and the bottom one's start a luma row further from the chroma, which sits by the even rows.
    /// </summary>
    static (int H, int V) ChromaPosition(AVPixelFormat format, AVChromaLocation location, int? field)
    {
        var desc = ffmpeg.av_pix_fmt_desc_get(format);
        int subX = desc == null ? 0 : desc->log2_chroma_w, subY = desc == null ? 0 : desc->log2_chroma_h;
        int x, y;
        ffmpeg.av_chroma_location_enum_to_pos(&x, &y, location == AVChromaLocation.AVCHROMA_LOC_UNSPECIFIED ? AVChromaLocation.AVCHROMA_LOC_CENTER : location);
        y *= (1 << subY) - 1;
        if (field is { } parity)
            y = (y + (parity == 1 ? (256 << subY) - 256 : 0)) >> 1;
        return (subX != 0 ? x * ((1 << subX) - 1) : -513, subY != 0 ? y : -513);
    }

    /// <summary>Frees the converter's buffers.</summary>
    public void Dispose()
    {
        for (int i = 0; i < 2; i++)
        {
            if (_toRows[i] != null)
                ffmpeg.sws_freeContext(_toRows[i]);
            _toRows[i] = null;
        }

        Free(ref _srcField);
        Free(ref _bgrField);
        if (_toBgr != null)
        {
            var s = _toBgr;
            ffmpeg.sws_free_context(&s);
            _toBgr = null;
        }

        Free(ref _bgr);
    }

    static void Free(ref AVFrame* frame)
    {
        var f = frame;
        if (f != null)
            ffmpeg.av_frame_free(&f);
        frame = null;
    }

    static void Check(int ret, string what)
    {
        if (ret < 0)
            throw new FrameReaderException(FrameReaderError.DecodeFailed, $"FFmpeg ({what}): {FFmpegLibraries.ErrorMessage(ret)}");
    }
}
