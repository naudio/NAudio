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
compressor, four drives, a phaser, a chorus, a vibrato, a tremolo, a delay and a reverb. Any of them
can go on either side of the amp, where they run in mono before it and in stereo after it. With more
than four pedals the board splits into two pages, one for each side of the amp.

The drives are in the style of a Tube Screamer (Jade Drive), a Klon Centaur (Golden Steed), a BOSS Blues
Driver (Sky Blues) and a RAT (Black Rodent). As on a RAT, the Rodent's filter knob takes treble away.

To save a preset, type a new name in the preset box and press **Save**. Presets hold the pedals, amp and
cabinet, but not the input and master volumes. They are kept in `%LocalAppData%\NAudioGuitarRig`.

The tuner listens to the guitar before anything else does, so you can tune while muted.
Click the word **TUNER** to turn it off.

The `...` buttons load your own `.nam` captures and cabinet impulse responses. There are thousands of
captures on [TONE3000](https://www.tone3000.com/).

If you hear crackles, watch **Late buffers** at the bottom right and choose a larger buffer.

## How it is put together

- `Engine/` has the audio code and doesn't use WPF. `RigChain` is the signal path, `AsioRig` runs it live,
  `RecordingSource` runs it on a recording, and `DriveEffect` is the base of the four drives, which model
  the clipping stages of the originals.
  `PedalCatalog` dresses NAudio's own effects as the other pedals, and `Tuner` finds the pitch.
  `tests/NAudioGuitarRig.Tests` compiles this folder directly.
- `ViewModels/`, `Controls/` and `Theme.xaml` are the pedalboard.
- `Assets/` has the amp captures, cabinets and guitar recording. They were made by others and are MIT licensed:
  see [CREDITS.txt](Assets/CREDITS.txt).
