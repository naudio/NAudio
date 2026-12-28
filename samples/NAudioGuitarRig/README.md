# NAudio Guitar Rig

A live guitar rig for Windows: an overdrive pedal, a Neural Amp Modeler amp and speaker
cabinet, then a delay and a reverb.

1. Plug a guitar into an instrument (Hi-Z) input on an ASIO audio interface.
2. Pick the ASIO device and the input the guitar is on, then press **Play live**. The list shows every
   installed ASIO driver, connected or not. The app remembers the last setup that worked.
3. It starts muted, in case the input is a live microphone. Press **Mute** to hear it, and turn off
   your interface's direct monitoring, or you will hear the dry guitar as well.

No guitar to hand? **Play recording** loops a dry guitar recording through the rig on the
default Windows output.

Drag a knob up or down to turn it (hold Shift for fine control), or double-click it to reset it.
The `...` buttons load your own `.nam` captures and cabinet impulse responses. There are thousands of
captures on [TONE3000](https://www.tone3000.com/).

If you hear crackles, watch **Late buffers** at the bottom right and choose a larger buffer.

## How it is put together

- `Engine/` has the audio code and doesn't use WPF. `RigChain` is the signal path, `AsioRig` runs it live,
  `RecordingSource` runs it on a recording, and `ScreamerEffect` is the overdrive, a circuit-based model.
  `tests/NAudioGuitarRig.Tests` compiles this folder directly.
- `ViewModels/`, `Controls/` and `Theme.xaml` are the pedalboard.
- `Assets/` has the amp captures, cabinets and guitar recording. They were made by others and are MIT licensed:
  see [CREDITS.txt](Assets/CREDITS.txt).
