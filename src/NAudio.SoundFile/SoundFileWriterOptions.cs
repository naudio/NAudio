namespace NAudio.SoundFile;

/// <summary>
/// Optional configuration for a <see cref="SoundFileWriter"/>.
/// </summary>
/// <remarks>
/// Compression quality is deliberately not part of the format value:
/// libsndfile sets it <em>after</em> the file is opened via
/// <c>sf_command</c>, so it lives here rather than on
/// <see cref="SoundFileSubtype"/>.
/// </remarks>
public class SoundFileWriterOptions
{
    /// <summary>
    /// The sample encoding stored in the file.
    /// <see cref="SoundFileSubtype.Default"/> (the default) lets the
    /// writer pick the natural subtype for the major format.
    /// </summary>
    public SoundFileSubtype Subtype { get; set; } = SoundFileSubtype.Default;

    /// <summary>
    /// VBR encoding quality for Vorbis/Opus/MP3, from 0.0 (smallest) to 1.0
    /// (best). When <c>null</c> the codec default is used. Applied via
    /// <c>SFC_SET_VBR_ENCODING_QUALITY</c> after the file is opened.
    /// </summary>
    public double? VbrQuality { get; set; }

    /// <summary>
    /// Compression level from 0.0 to 1.0. For FLAC, 0.0 is fastest and
    /// 1.0 is smallest; for MP3 in constant or average bitrate mode the
    /// native encoder maps this inversely to a bitrate range determined
    /// by the sample rate (and may round to a supported bitrate).
    /// Applied via <c>SFC_SET_COMPRESSION_LEVEL</c> after opening.
    /// When <c>null</c> the codec default is used unless an explicit
    /// <see cref="BitrateMode"/> needs a compression setting.
    /// </summary>
    public double? CompressionLevel { get; set; }

    /// <summary>
    /// Explicit bitrate mode for an encoder that supports
    /// <c>SFC_SET_BITRATE_MODE</c> (e.g. MP3). When <c>null</c> the
    /// codec's mode is unchanged. Specify <see cref="CompressionLevel"/>
    /// to control constant or average bitrate; <see cref="VbrQuality"/>
    /// is only valid with variable bitrate mode.
    /// </summary>
    /// <remarks>
    /// If a mode is specified without a compression level or VBR quality,
    /// a compression level of 0.5 is used. This initializes the native
    /// compression setting before the mode command (libsndfile's MPEG
    /// writer reinterprets that setting when changing modes).
    /// Unsupported modes or codecs raise a <see cref="SoundFileException"/>.
    /// </remarks>
    public SoundFileBitrateMode? BitrateMode { get; set; }

    /// <summary>
    /// Clip out-of-range samples when converting float input to an
    /// integer subtype (e.g. PCM 16/24). <c>true</c> by default — without
    /// it, libsndfile <em>wraps</em> a sample above 1.0 into loud
    /// distortion. Turn off only if you have a specific reason.
    /// </summary>
    public bool Clipping { get; set; } = true;

    /// <summary>
    /// Metadata (title/artist/album/…) to embed. Written before the
    /// first audio frame. Codec support varies (Vorbis comments for
    /// FLAC/Ogg/Opus, a limited LIST/INFO set for WAV/AIFF); unsupported
    /// fields are silently ignored. <c>null</c> writes no tags.
    /// </summary>
    public SoundFileTags? Tags { get; set; }
}
