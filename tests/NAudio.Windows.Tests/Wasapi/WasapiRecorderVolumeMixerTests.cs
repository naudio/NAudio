using System;
using System.Reflection;
using System.Threading.Tasks;
using NAudio.CoreAudioApi;
using NAudio.CoreAudioApi.Interfaces;
using NAudio.Wave;
using NUnit.Framework;

namespace NAudio.Windows.Tests.Wasapi;

/// <summary>
/// Tests <see cref="WasapiRecorderBuilder.WithHiddenFromVolumeMixer"/>. Windows has no API to ask whether a
/// session is hidden, so these check what is passed to WASAPI and that the recorder gets its own session.
/// </summary>
[TestFixture]
[Platform("Win")]
public class WasapiRecorderVolumeMixerTests
{
    [TestCase(false)]
    [TestCase(true)]
    public void HiddenRecorderUsesHideFlagAndItsOwnSession(bool eventSync)
    {
        var first = Initialize(eventSync, hide: true);
        var second = Initialize(eventSync, hide: true);

        Assert.Multiple(() =>
        {
            Assert.That(first.Flags.HasFlag(AudioClientStreamFlags.SessionDisplayHide), Is.True);
            Assert.That(first.Session, Is.Not.EqualTo(Guid.Empty));
            Assert.That(second.Session, Is.Not.EqualTo(first.Session));
        });
    }

    [Test]
    public void RecorderIsInDefaultSessionAndVisibleByDefault()
    {
        var (flags, session) = Initialize(eventSync: true, hide: false);

        Assert.That(flags, Is.EqualTo(AudioClientStreamFlags.AutoConvertPcm | AudioClientStreamFlags.SrcDefaultQuality |
            AudioClientStreamFlags.EventCallback));
        Assert.That(session, Is.EqualTo(Guid.Empty));
    }

    [TestCase(false, 1)]
    [TestCase(true, 2)]
    [Category("IntegrationTest")]
    public void OnlyAHiddenLoopbackRecorderIsSeparateFromTheAppsDefaultSession(bool hide, int expectedSessions)
    {
        using var enumerator = new MMDeviceEnumerator();
        if (!enumerator.HasDefaultAudioEndpoint(DataFlow.Render, Role.Console))
            Assert.Ignore("No default render device.");
        using var device = enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Console);
        // Opens the default session, as an app does by playing audio or reading WasapiPlayer.Volume.
        using var defaultSession = device.CreateAudioClient();
        defaultSession.Initialize(AudioClientShareMode.Shared, AudioClientStreamFlags.None, 1000000, 0,
            defaultSession.MixFormat, Guid.Empty);
        var before = CountSessions(device.ID);

        var builder = new WasapiRecorderBuilder().WithDevice(device).WithLoopbackCapture();
        using var recorder = (hide ? builder.WithHiddenFromVolumeMixer() : builder).Build();
        recorder.StartRecording();

        Assert.That(CountSessions(device.ID) - before, Is.EqualTo(expectedSessions - 1));
    }

    [Test]
    [Category("IntegrationTest")]
    public void LowLatencyAcceptsHiddenSession()
    {
        using var enumerator = new MMDeviceEnumerator();
        if (!enumerator.HasDefaultAudioEndpoint(DataFlow.Capture, Role.Console))
            Assert.Ignore("No default capture device.");
        using (var visible = new WasapiRecorderBuilder().WithLowLatency().Build())
        {
            visible.StartRecording();
            if (!visible.LowLatencyActive)
                Assert.Ignore($"Low latency is not available: {visible.LowLatencyUnavailableReason}");
        }

        using var hidden = new WasapiRecorderBuilder().WithLowLatency().WithHiddenFromVolumeMixer().Build();
        hidden.StartRecording();

        Assert.That(hidden.LowLatencyActive, Is.True, hidden.LowLatencyUnavailableReason);
    }

    [Test]
    [Category("IntegrationTest")]
    public async Task ProcessLoopbackIgnoresTheOption()
    {
        if (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 19041))
            Assert.Ignore("Process loopback requires Windows 10 2004.");
        await using var recorder = await new WasapiRecorderBuilder()
            .WithProcessLoopback((uint)Environment.ProcessId).WithHiddenFromVolumeMixer().BuildAsync();

        // Its virtual device rejects the hide flag, so passing it on would throw here.
        Assert.DoesNotThrow(recorder.StartRecording);
    }

    private static int CountSessions(string deviceId)
    {
        // A fresh device, because the session list is a snapshot.
        using var enumerator = new MMDeviceEnumerator();
        using var device = enumerator.GetDevice(deviceId);
        var sessions = device.AudioSessionManager.Sessions;
        int count = 0;
        for (int i = 0; i < sessions.Count; i++)
        {
            if (sessions[i].GetProcessID == Environment.ProcessId)
                count++;
        }
        return count;
    }

    private static (AudioClientStreamFlags Flags, Guid Session) Initialize(bool eventSync, bool hide)
    {
        var fake = new FakeAudioClient();
        // Use the routing constructor to supply an in-process audio client without audio hardware.
        var constructor = typeof(WasapiRecorder).GetConstructor(BindingFlags.Instance | BindingFlags.NonPublic, null,
            [typeof(AudioClient), typeof(bool), typeof(int), typeof(WaveFormat), typeof(string), typeof(bool), typeof(bool), typeof(bool)], null);
        using var recorder = (WasapiRecorder)constructor.Invoke(
            [new AudioClient(fake), eventSync, 10, new WaveFormat(48000, 16, 2), null, true, false, hide]);
        recorder.StartRecording();
        return (fake.Flags, fake.Session);
    }

    private sealed class FakeAudioClient : IAudioClient
    {
        private const int E_NOINTERFACE = unchecked((int)0x80004002);

        public AudioClientStreamFlags Flags { get; private set; }
        public Guid Session { get; private set; }

        public int Initialize(AudioClientShareMode shareMode, AudioClientStreamFlags flags,
            long bufferDuration, long periodicity, IntPtr format, in Guid sessionGuid)
        {
            Flags = flags;
            Session = sessionGuid;
            return 0;
        }

        // Ends the capture thread straight away; only initialization matters here.
        public int GetService(in Guid interfaceId, out IntPtr interfacePointer)
        {
            interfacePointer = IntPtr.Zero;
            return E_NOINTERFACE;
        }

        public int SetEventHandle(IntPtr eventHandle) => 0;
        public int Start() => 0;
        public int Stop() => 0;
        public int Reset() => 0;
        public int GetBufferSize(out uint bufferSize) => throw new NotSupportedException();
        public int GetStreamLatency(out long latency) => throw new NotSupportedException();
        public int GetCurrentPadding(out int currentPadding) => throw new NotSupportedException();
        public int IsFormatSupported(AudioClientShareMode shareMode, IntPtr format, out IntPtr closestMatchFormat) => throw new NotSupportedException();
        public int GetMixFormat(out IntPtr deviceFormatPointer) => throw new NotSupportedException();
        public int GetDevicePeriod(out long defaultDevicePeriod, out long minimumDevicePeriod) => throw new NotSupportedException();
    }
}
