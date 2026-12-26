using System;
using System.Runtime.InteropServices;
using NAudio.CoreAudioApi;
using NAudio.CoreAudioApi.Interfaces;

namespace NAudio.Wave;

/// <summary>
/// Calls IAudioClient::Initialize for <see cref="WasapiRecorder"/> and the obsolete
/// <see cref="WasapiCapture"/>, following the WASAPI rules for exclusive event-driven streams.
/// </summary>
internal static class AudioClientInitializer
{
    private const double ReftimesPerSec = 10000000;

    /// <summary>
    /// Initializes <paramref name="audioClient"/>. Exclusive event-driven streams need a periodicity equal
    /// to the buffer duration; every other combination passes zero. If such a stream is rejected with
    /// AUDCLNT_E_BUFFER_SIZE_NOT_ALIGNED, retries once on a new client with the duration the device asked for.
    /// </summary>
    /// <param name="audioClient">
    /// The caller's client, with any client properties already applied. Replaced if a retry is needed. If this
    /// method throws, it still refers to a client that the caller owns and has not been disposed here.
    /// </param>
    /// <param name="shareMode">Share mode.</param>
    /// <param name="flags">Stream flags. EventCallback selects event-driven behaviour.</param>
    /// <param name="bufferDuration">Requested buffer duration in 100-nanosecond units.</param>
    /// <param name="waveFormat">Stream format.</param>
    /// <param name="createClient">Creates a replacement client for the same endpoint.</param>
    /// <param name="applyClientProperties">Reapplies client properties to a replacement client, if any are in use.</param>
    /// <param name="sessionGuid">Audio session to join or create. The default is the process's default session.</param>
    /// <returns>The buffer duration the client was initialized with, in 100-nanosecond units.</returns>
    public static long Initialize(ref AudioClient? audioClient, AudioClientShareMode shareMode,
        AudioClientStreamFlags flags, long bufferDuration, WaveFormat waveFormat,
        Func<AudioClient> createClient, Action<AudioClient>? applyClientProperties = null,
        Guid sessionGuid = default)
    {
        var client = audioClient ?? throw new ObjectDisposedException(nameof(AudioClient));

        if (shareMode != AudioClientShareMode.Exclusive || (flags & AudioClientStreamFlags.EventCallback) == 0)
        {
            client.Initialize(shareMode, flags, bufferDuration, 0, waveFormat, sessionGuid);
            return bufferDuration;
        }

        try
        {
            client.Initialize(shareMode, flags, bufferDuration, bufferDuration, waveFormat, sessionGuid);
            return bufferDuration;
        }
        catch (COMException ex) when (ex.ErrorCode == AudioClientErrorCode.BufferSizeNotAligned)
        {
            // Handled below. After this error GetBufferSize reports the next highest aligned size.
        }

        long alignedDuration = (long)(ReftimesPerSec / waveFormat.SampleRate * client.BufferSize + 0.5);

        // Create the replacement before giving up the old client, so that the caller is never left holding a
        // disposed one. The old client must still be released before the new one is initialized.
        var replacement = createClient();
        audioClient = replacement;
        client.Dispose();

        applyClientProperties?.Invoke(replacement);
        replacement.Initialize(shareMode, flags, alignedDuration, alignedDuration, waveFormat, sessionGuid);
        return alignedDuration;
    }
}
