## Play an Audio File on macOS with Audio Queue Services

On macOS there is no WASAPI or WaveOut. The `NAudio.MacOS` package adds
`AudioQueuePlayer`, an `IWavePlayer` that plays through Apple's Audio
Queue Services. It is referenced explicitly (it is not part of the `NAudio`
meta-package), and it ships pre-release only while its API settles, so
`--prerelease` is required:

```sh
dotnet add package NAudio.MacOS --prerelease
```

> [!IMPORTANT]
The previous `CoreAudioPlayer` and `CoreAudioRecorder` classes, built on the low-level HAL API,
are still available in earlier preview versions of the `NAudio.MacOS` package, but they will
not receive further fixes. Their source code can be found in the NAudio repository at
https://github.com/naudio/NAudio/tree/0776b81aad04e5270f48df83f271f9d9c7e18c1b/src/NAudio.MacOS

The `AudioQueuePlayer` can play any `IWaveProvider` you give to it. 
For a WAV file, you can use `WaveFileReader` from the Core library:

```c#
using NAudio.Wave;

using (var audioFile = new WaveFileReader("any.wav"))
using (var outputDevice = new AudioQueuePlayerBuilder().Build())   // default output device
{
    outputDevice.Init(audioFile);
    outputDevice.Play();
    while (outputDevice.PlaybackState == PlaybackState.Playing)
    {
        Thread.Sleep(200);
    }
}
```

> [!NOTE]
The `AudioQueuePlayer` does not require any device format negotiation to be done
by your side. The Audio Queue converts the format of your wave provider to the format of the device.

> [!NOTE]
The player queues audio ahead of the device, so a garbage collection or a slow
provider does not interrupt playback unless it takes longer than the queued audio.
Use `WithLatency` (milliseconds, 100 by default) and `WithNumberOfBuffers` (4 for the default latency)
in the builder to trade latency against the risk of dropouts.

### Building player instances

The Audio Queue provides a handful of settings that you can use to configure
the player before creating an instance of it. For this reason, a builder class
is provided, called `AudioQueuePlayerBuilder` and it is located into the `NAudio.Wave` namespace:

```c#

using System.Threading.Tasks;

using NAudio.MacOS.CoreAudio;
using NAudio.MacOS.AudioToolbox;

namespace NAudio.Wave;

public sealed class AudioQueuePlayerBuilder
{
    public AudioQueuePlayerBuilder WithLatency(int latencyMs);

    public AudioQueuePlayerBuilder WithNumberOfBuffers(int bufferCount);

    public AudioQueuePlayerBuilder WithDevice(AudioDevice device);

    public AudioQueuePlayerBuilder WithDefaultDeviceStreamRouting();

    public AudioQueuePlayerBuilder WithTimePitchAlgorithm(TimePitchAlgorithm a);

    public AudioQueuePlayer Build();

    public Task<AudioQueuePlayer> BuildAsync();
}
```

> [!NOTE]
You may also build an Audio Queue Player asynchronously, with the `BuildAsync` method.
Note that the method captures the synchronization context of the thread where
`BuildAsync` is called, and the playback stopped events are dispatched on that
synchronization context, if one is set.

#### The `WithLatency` method

For the audio queue to play audio, the class internally allocates buffers
and sets their size based on this value. This method specifies the total amount
of audio, in milliseconds, that all of those buffers hold together. It is divided
evenly between them: with the default settings, 100 milliseconds are divided
into 4 buffers of 25 milliseconds each.

The player keeps all the buffers queued, so a greater value makes changes to your audio
heard later, but also gives your audio provider more time before playback is interrupted.

The default latency value assigned by the builder is 0.1 seconds (100 milliseconds).

> [!NOTE]
This method throws `ArgumentOutOfRangeException` if the provided latency value is less than 1.

#### The `WithNumberOfBuffers` method

This sets how many buffers the total latency is divided into. If you do not call it,
the builder chooses the number so that each buffer holds about 25 milliseconds,
with a minimum of 4 and a maximum of 48 buffers.

It does not change the latency: more buffers means smaller and more frequent reads
from your audio provider, and fewer buffers means larger and less frequent ones.
If you hear discontinuities (sound is 'glitching'), increase the latency with `WithLatency` instead.

> [!NOTE]
This method throws `ArgumentOutOfRangeException` if the provided number of buffers is less than 1.

#### The `WithDevice` method

The default for an Audio Queue player is to follow the default playback device
that macOS uses. With this method, you can specify a Core Audio HAL `AudioDevice`
that indicates the audio device to use for doing playback.

> [!NOTE]
This method throws `ArgumentNullException` if the device you provide to it
is `null`.

##### Choosing an output device

If you do not want to follow the default playback device to perform the playback,
you can enumerate the available devices on the system by getting the `Devices`
property on the HAL's audio system object:

```c#
using NAudio.MacOS.CoreAudio;

// Enumerate all the devices that provide output.
foreach (var device in AudioSystemObject.Instance.Devices)
{
    if (device.GetStreams(AudioObjectPropertyScopeConstants.Output).Length > 0)
    {
        Console.WriteLine($"{device.Name} - {device.Manufacturer}");
    }
}
// Once you have selected an audio device, you can give it to the player:
// using var createdPlayer = new AudioQueuePlayerBuilder().WithDevice(chosenDevice).Build();
```

> [!NOTE]
The `Devices` property returns all the devices installed to the system at the time of calling it.
That includes input and output devices.

> [!NOTE]
You can also retrieve a hidden device by using the `ConvertUIDToDevice` method,
that is provided in the instance of the audio system object.
You have to know it's UID to retrieve such device.
You can also always retrieve the UID of the device, 
by calling the `DeviceUID` property on the device object. 
For the `AudioQueuePlayer`, you can retrieve the device object 
that you gave to the builder from the `Device` property. It is `null` when the player follows the default device.

> [!NOTE]
Building a `AudioQueuePlayer` instance with the default device routing
may result in a `InvalidOperationException` exception, if there is not a proper
output device that macOS can use to render your audio.

#### The `WithDefaultDeviceStreamRouting` method

This method instructs the audio queue to follow the default playback device.
So, this is the exact opposite of what the `WithDevice` method does.
It is useful if you finally settled on following the default device and you want
to undo a previous `WithDevice` call.

#### The `WithTimePitchAlgorithm` method

This method enables the use of time-pitch during playback. The Audio Queue provides
several different algorithms for you to use, and there's also the default option which
uses whatever best algorithm macOS has determined.

Once you enable the time-pitch, you can modify several properties on the created
Audio Queue Player:

```c#
createdPlayer.PlayRate = 0.8f;

// Or, if you have specified the Spectral time-pitch algorithm:
createdPlayer.Pitch = 1400;
```

### Changing the playback volume

The gain of the player can be changed by setting the `Volume` property on the `AudioQueuePlayer` instance.
This only affects the audio played by this player, not the volume of the device:

```c#
createdPlayer.Volume = 0.8f;
```

In some cases, you might be able to modify the volume of the device per-channel.
To do this, retrieve the device's control list (if possible) and enumerate through the controls.
The player must have been built with `WithDevice`, otherwise its `Device` property is `null`:

```c#
foreach (var control in createdPlayer.Device.ControlList)
{
    if (control is AudioLevelControl lc && lc.Kind == AudioControlKind.VolumeControl)
    {
        System.Console.WriteLine("Modifying volume of channel {0}.", lc.Element);
        lc.ScalarValue = 0.8f;
    }
}
```

> [!WARNING]
The above code snippet directly modifies the hardware volume control of the device. 
It is not recommended to modify this value as the user of the OS sets this to a desired value. 
If you want to modify the gain without disrupting the user's value, use the Audio Queue's `Volume` property instead.
