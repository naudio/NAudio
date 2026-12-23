using System;
using System.Linq;
using System.Threading;
using NAudio.CoreAudioApi;
using NAudio.Wave;
using NUnit.Framework;

namespace NAudio.Windows.Tests.Wasapi;

/// <summary>
/// Captures from a real device in exclusive mode (#1531). Audio is only counted, never stored.
/// </summary>
[TestFixture]
[Platform("Win")]
[Category("IntegrationTest")]
public class WasapiExclusiveCaptureTests
{
    private static readonly WaveFormat[] CandidateFormats =
        new[] { 48000, 44100, 32000, 16000 }
            .SelectMany(rate => new[] { 2, 1 }.Select(channels => new WaveFormat(rate, 16, channels)))
            .ToArray();

    [TestCase(true, 100)]
    [TestCase(true, 37)]
    [TestCase(true, 10)]
    [TestCase(false, 100)]
    public void WasapiRecorderCapturesInExclusiveMode(bool eventSync, int bufferMilliseconds)
    {
        var (device, format) = FindExclusiveCaptureDevice();
        var builder = new WasapiRecorderBuilder()
            .WithDevice(device)
            .WithExclusiveMode()
            .WithFormat(format)
            .WithBufferLength(bufferMilliseconds);
        using var recorder = (eventSync ? builder.WithEventSync() : builder.WithPollingSync()).Build();
        using var dataArrived = new ManualResetEventSlim();
        using var stopped = new ManualResetEventSlim();
        Exception error = null;
        recorder.DataAvailable += (buffer, _, _, _) =>
        {
            if (buffer.Length > 0)
                dataArrived.Set();
        };
        recorder.RecordingStopped += (_, e) =>
        {
            error = e.Exception;
            stopped.Set();
        };

        StartOrIgnoreIfInUse(recorder.StartRecording);
        var gotData = dataArrived.Wait(5000);
        recorder.StopRecording();

        Assert.That(stopped.Wait(5000), Is.True, "RecordingStopped was not raised");
        Assert.That(error, Is.Null);
        Assert.That(gotData, Is.True, "No audio data arrived");
        Assert.That(recorder.LatencyMilliseconds, Is.GreaterThan(0));
    }

    [Test]
    public void WasapiCaptureCapturesInExclusiveEventMode()
    {
        var (device, format) = FindExclusiveCaptureDevice();
#pragma warning disable CS0618 // Type or member is obsolete
        using var capture = new WasapiCapture(device, true, 37);
#pragma warning restore CS0618 // Type or member is obsolete
        capture.ShareMode = AudioClientShareMode.Exclusive;
        capture.WaveFormat = format;
        using var dataArrived = new ManualResetEventSlim();
        using var stopped = new ManualResetEventSlim();
        Exception error = null;
        capture.DataAvailable += (_, e) =>
        {
            if (e.BytesRecorded > 0)
                dataArrived.Set();
        };
        capture.RecordingStopped += (_, e) =>
        {
            error = e.Exception;
            stopped.Set();
        };

        StartOrIgnoreIfInUse(capture.StartRecording);
        var gotData = dataArrived.Wait(5000);
        capture.StopRecording();

        Assert.That(stopped.Wait(5000), Is.True, "RecordingStopped was not raised");
        Assert.That(error, Is.Null);
        Assert.That(gotData, Is.True, "No audio data arrived");
    }

    [TestCase(true)]
    [TestCase(false)]
    public void WasapiRecorderExplainsUnsupportedExclusiveFormat(bool eventSync)
    {
        var (device, _) = FindExclusiveCaptureDevice();
        var format = new WaveFormat(12345, 8, 7);
        var builder = new WasapiRecorderBuilder().WithDevice(device).WithExclusiveMode().WithFormat(format);
        using var recorder = (eventSync ? builder.WithEventSync() : builder.WithPollingSync()).Build();

        var ex = Assert.Throws<AudioFormatNotSupportedException>(recorder.StartRecording);

        Assert.That(ex.RequestedFormat, Is.SameAs(format));
        Assert.That(ex.Message, Does.Contain("exclusive mode").And.Contain("WithFormat"));
    }

    private static void StartOrIgnoreIfInUse(Action start)
    {
        try
        {
            start();
        }
        catch (AudioDeviceInUseException)
        {
            Assert.Ignore("The capture device is in use by another application.");
        }
    }

    // The default device if it will do, otherwise any active one.
    private static (MMDevice Device, WaveFormat Format) FindExclusiveCaptureDevice()
    {
        using var enumerator = new MMDeviceEnumerator();
        var devices = enumerator.EnumerateAudioEndPoints(DataFlow.Capture, DeviceState.Active).ToList();
        if (devices.Count == 0)
            Assert.Ignore("There is no active capture device.");

        var defaultId = enumerator.HasDefaultAudioEndpoint(DataFlow.Capture, Role.Console)
            ? enumerator.GetDefaultAudioEndpoint(DataFlow.Capture, Role.Console).ID
            : null;
        foreach (var device in devices.OrderByDescending(d => d.ID == defaultId))
        {
            using var client = device.CreateAudioClient();
            try
            {
                var format = CandidateFormats.FirstOrDefault(f => client.IsFormatSupported(AudioClientShareMode.Exclusive, f));
                if (format != null)
                {
                    TestContext.Out.WriteLine($"{device.FriendlyName}: {format}");
                    return (device, format);
                }
            }
            catch (CoreAudioException)
            {
                // e.g. exclusive mode disabled for this endpoint; try the next
            }
        }
        Assert.Ignore("No active capture device supports a 16-bit PCM format in exclusive mode.");
        return default;
    }
}
