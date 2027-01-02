# NAudio Drum Machine

A drum machine for Windows, with sixteen pads, a step sequencer and a mixer.

Press **Play** (or Space) to hear the demo, and play along with the mouse, a MIDI keyboard or pad
controller, or the computer's keyboard: the letters and numbers on the pads are the keys that play them, and
Shift makes a hit louder. Pads answer to MIDI notes 36 to 51, starting from the bottom left.

Drop an audio file on a pad to load it. Drop several to fill that pad and the ones after it. Any format that
`AudioFileReader` can read will do.

Once a pad has a sound from a file, the arrows beside **Reset** step through the other sounds in the same folder,
keeping the pad's settings. Each one plays as it loads, or you can leave the pattern running to hear it in place.

A pad goes by the name of its sound until you give it a name of its own. Click the name at the bottom left, double-click
it on a mixer channel, or press Ctrl+R. The new name stays when you load a different sound, and the line below it always
shows which sound is loaded. Clear the name to go back to that of the sound.

Click a pad to change its sound with the knobs at the bottom:

* **Pitch** also changes how fast the sound plays, as on a classic sampler.
* **Attack** and **Decay** shape the volume. The bright part of the picture is what you will hear.
* **Low cut** and **High cut** are filters, and are off until you move them.
* A pad stops any others that are playing in its **choke group**, as closing a hi-hat stops an open one.

Drag a knob up or down to turn it (hold Shift for fine control), or double-click it to reset it.

## Patterns

There are eight patterns, **A** to **H**. Choose one with its button or the keys F1 to F8. While playing, the
change waits for the current pattern to end, so you can switch between them live. The green bar shows which one is playing.

Click or drag to add and remove hits, and right-click for accents. You can edit a pattern, and change the tempo
and swing, while it plays.

Drag the gold marker above the steps to make a pattern shorter, or press Ctrl+Left and Ctrl+Right. Each one can have from
1 to 16 steps, so 12 makes a bar of 6/8 or 3/4. The hits past the end are dimmed, and come back if you make it longer. The
tempo is always in quarter notes, so 120 BPM is 80 of the two main beats in 6/8.

**Presets** has some to start from, which also set the tempo and swing, and **Edit**
can copy one pattern to another.

The app remembers the patterns, pads and mixer for next time.

## Kits

**Kit** saves the pads as a `.drumkit` file: their names, sounds, knobs, levels and sends, but not the patterns,
effects, mutes or solos. Open one from the same menu, or drop it on the pads. It is a JSON file that refers to your
audio files by their full paths, so a pad goes back to its built-in sound if its file has moved.

## Export

**Export** saves the pattern that is showing, or every pattern that isn't empty, one after another:

* A **WAV** file sounds the same as playing it live, with the mixer and effects, but always at full volume. One pattern
  loops without a gap, and all of them end with the last sounds ringing out.
* A **MIDI** file has the notes on channel 10, with the tempo and swing, to load into other music software.
  Its time signature is worked out from the length, so 12 steps are always 6/8.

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
* `GrooveExporter` plays a copy of the machine into a file, faster than real time, or writes the notes with
  `MidiEventCollection`.
* `KitFile` reads and writes kits.
* `EffectRack` holds the effects. The reverb and delay are each on a `SendBus`, which the voices add to.
* `DrumSound` is a sound in memory, and `DrumSynth` makes the ones in the built-in kit.

Playback uses `WasapiPlayer` in low-latency
shared mode where the device supports it.
