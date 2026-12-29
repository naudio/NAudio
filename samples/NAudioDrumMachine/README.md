# NAudio Drum Machine

A drum machine for Windows, with sixteen pads, a step sequencer and a mixer.

Press **Play** (or Space) to hear the demo pattern, and play along with the mouse, a MIDI keyboard or pad
controller, or the computer's keyboard: the letters and numbers on the pads are the keys that play them, and
Shift makes a hit louder. Pads answer to MIDI notes 36 to 51, starting from the bottom left.

Drop an audio file on a pad to load it. Drop several to fill that pad and the ones after it. Any format that
`AudioFileReader` can read will do.

Click a pad to change its sound with the knobs at the bottom:

* **Pitch** also changes how fast the sound plays, as on a classic sampler.
* **Attack** and **Decay** shape the volume. The bright part of the picture is what you will hear.
* **Low cut** and **High cut** are filters, and are off until you move them.
* A pad stops any others that are playing in its **choke group**, as closing a hi-hat stops an open one.

Drag a knob up or down to turn it (hold Shift for fine control), or double-click it to reset it.

In the pattern, click or drag to add and remove hits, and right-click for accents. You can edit it, and change
the tempo and swing, while it plays. The app remembers the pads and the pattern for next time.

## Mixer

Press **Mixer** to see a channel for each pad, with a fader, mute, solo and how much to send to the reverb and
delay. While any pad is soloed, only the soloed ones can be heard. The delay follows the tempo.

Everything then goes through an equalizer, a drive and a compressor, which start switched off, and a limiter,
which is always on and stops a lot of hits at once from clipping.

## How it works

The built-in kit is synthesized when the app starts, in `DrumSynth`, so there are no recordings to license.

`Engine/` has no UI code:

* `DrumMachine` is an `ISampleProvider` that mixes everything. It splits each buffer wherever a step falls, so
  the pattern is accurate to the sample whatever the buffer size. Live hits start at the next buffer.
* `StepClock` turns tempo and swing into sample positions.
* `DrumVoice` plays one hit, using the library's `InterpolatingSampleReader`, `DahdsrEnvelope` and
  `BiQuadFilter`.
* `EffectRack` holds the effects. The reverb and delay are each on a `SendBus`, which the voices add to.
* `DrumSound` is a sound in memory, and `DrumSynth` makes the ones in the built-in kit.

Playback uses `WasapiPlayer` in low-latency
shared mode where the device supports it.
