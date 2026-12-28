# NAudio Guitar Rig

A live guitar rig for Windows: a pedalboard, a Neural Amp Modeler amp and a speaker cabinet,
with room for four pedals before the amp and four after it.

1. Plug a guitar into an instrument (Hi-Z) input on an ASIO audio interface.
2. Pick the ASIO device and the input the guitar is on, then press **Play live**. The list shows every
   installed ASIO driver, connected or not. The app remembers the last setup that worked, and
   the board as you left it.
3. It starts muted, in case the input is a live microphone. Press **Mute** to hear it, and turn off
   your interface's direct monitoring, or you will hear the dry guitar as well.

No guitar to hand? **Play recording** loops a dry guitar recording through the rig on the
default Windows output.

Drag a knob up or down to turn it (hold Shift for fine control), or double-click it to reset it.
Press **+** to add a pedal, and use the buttons under each one to move it or take it off. There is a
compressor, four drives, a graphic equalizer, a phaser, a chorus, a vibrato, a tremolo, three delays
(digital, tape and analog) and four reverbs (room, hall, spring and plate). Any of them can go
on either side of the amp, where they run in mono before it and in stereo after it. With more than four
pedals the board splits into two pages, one for each side of the amp.

After the amp, the phaser, chorus, tremolo and all three delays have a **Stereo** switch. It makes the first three
sweep in opposite directions on each side, and the delays' echoes bounce from side to side. The room, hall and
plate reverbs are always in stereo there.

The drives are in the style of a Tube Screamer (Jade Drive), a Klon Centaur (Golden Steed), a BOSS Blues
Driver (Sky Blues) and a RAT (Black Rodent). As on a RAT, the Rodent's filter knob takes treble away.

A capture is of an amp at one setting, so **Bass**, **Middle** and **Treble** shape the sound that comes out of
it, by up to 12 dB either way, rather than copying a particular amp's controls. At 5 they do nothing. For finer
changes put the equalizer after the amp, or put it before the amp to change what drives it. Turn **Repeats** right up on the tape and analog delays
and the echoes keep going by themselves. For a slapback echo, use the tape one at about 115 ms with Repeats
nearly off, as the Rockabilly preset does.

## Amps and cabinets from TONE3000

Press the **TONE3000** button on the amp or the cabinet to choose from [TONE3000](https://www.tone3000.com), a
huge library of captures and impulse responses shared by musicians. You sign in and choose in your browser
(a free account is needed), and the tone is downloaded and loaded into the rig. Click its picture to see who
made it and to switch between its models. Downloads stay in the amp and cabinet lists and are kept in
`%LocalAppData%\NAudioGuitarRig\TONE3000`. Each has a license chosen by its creator, so check it before you
share a file or use it in a recording.

Press **Downloads** in the TONE3000 window to see every tone you have downloaded and the presets that use it.
Click one to load it, or press **Delete** to remove it from your computer.

## Presets

To save a preset, type a new name in the preset box and press **Save**. Presets hold the pedals, amp,
tone controls and cabinet, but not the input and master volumes. They are kept in `%LocalAppData%\NAudioGuitarRig`.
The rig comes back as you left it, and **Edited** next to the name means it differs from the saved preset.
Press **Reload** to undo your changes.

The tuner listens to the guitar before anything else does, so you can tune while muted.
Click the word **TUNER** to turn it off.

The `...` buttons load your own `.nam` captures and cabinet impulse responses.

If you hear crackles, watch **Late buffers** at the bottom right and choose a larger buffer.

## How it is put together

- `Engine/` has the audio code and doesn't use WPF. `RigChain` is the signal path, `AsioRig` runs it live,
  `RecordingSource` runs it on a recording, and `DriveEffect` is the base of the four drives, which model
  the clipping stages of the originals.
  `ToneStackEffect`, `VintageDelayEffect`, `RecordedReverbEffect` and `GraphicEqEffect` were written for this sample too. The
  other pedals use NAudio's own effects. `PedalCatalog` builds them all, and `Tuner` finds the pitch.
- `Tone3000/` signs in to TONE3000 and downloads tones. The publishable key in `Tone3000Client` belongs to this
  sample. If you build your own app on it, get one from the settings page of your account, and read their
  [rules for apps](https://www.tone3000.com/api).
- `tests/NAudioGuitarRig.Tests` compiles `Engine/` and `Tone3000/` directly, without WPF.
- `ViewModels/`, `Controls/` and `Theme.xaml` are the pedalboard.
- `Assets/` has the amp captures, cabinets, reverbs and guitar recording. All are MIT licensed, and most were made by others:
  see [CREDITS.txt](Assets/CREDITS.txt).
