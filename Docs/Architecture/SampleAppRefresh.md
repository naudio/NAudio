# Sample app refresh

The samples are moving from two large collections of small demos, `NAudioDemo` and `NAudioWpfDemo`, to a set of
standalone apps that are fun to use. This records why, what is planned, and what the apps have taught us about the
library.

## Goals

1. Show what NAudio can do, with apps that people might really build with it.
2. Make testing easier and more enjoyable.
3. Find gaps and bugs in the library, to fix or to put on the roadmap.
4. Try out new components that could move into the library.
5. Cover a broad range of NAudio's features.

The apps are for Windows for now. Some could become cross-platform later, so each keeps its audio code in an `Engine`
folder with no UI in it, and avoids Windows-only code there where it can.

## The apps

| App | Status | Shows |
| --- | --- | --- |
| [Guitar rig](../../samples/NAudioGuitarRig/README.md) | Done | ASIO, effects, Neural Amp Modeler |
| [Drum machine](../../samples/NAudioDrumMachine/README.md) | Done | Sequencing, mixing, MIDI in, export |
| [DAW](../../samples/NAudioDaw/README.md) | Done | Recording, editing, VST 3 effects |
| [Media player](../../samples/NAudioMediaPlayer/README.md) | Done | File formats, gapless playback, output devices, EQ, visualizations |
| MIDI player | Planned | Sequencer and SoundFonts, with a piano roll and tempo changes |
| Synthesizer | Planned | MIDI in, oscillators, LFOs, filters, effects |
| Live VST 3 instrument host | Planned | A patch for each song, with its own tempo and instruments across the keyboard |
| Network chat | Planned | Capture, encoding, timestamped packets, echo cancellation |

They are in the order we expect to make them, because each leaves behind something that the next one needs: an output
device picker, then MIDI input and an on-screen keyboard, then an instrument for the live host to play. Network chat
depends on none of the others, so it can move.

The media player's output device picker is in [`samples/SharedAudio`](../../samples/SharedAudio). It covers WASAPI, ASIO,
WaveOut and DirectSound. An app that uses it needs references to `NAudio`, `NAudio.Asio`, `NAudio.Dmo` and `NAudio.Wasapi`.

Ideas for later in the media player: internet radio, volume levelling, which needs a loudness meter that the library doesn't
have, and crossfading.

## The old demos

* `NAudioWpfDemo` will get a start page that launches the standalone apps.
* As each app replaces an old demo completely, the old one is removed in its own pull request.
* Small demos stay for anything that no app covers, such as device topology and Media Foundation transforms.
* What happens to `NAudioDemo` is decided at the end, once we can see what is left in it.

## Working on an app

* Agree a small first version, then try it before adding more.
* Fix library bugs in their own pull requests.
* New components start in the app, and move to the library once the way they sound and are used has settled.

## Library gaps

Found while making the media player:

* **Trimming MP3s.** `Mp3FileReader` doesn't remove the silence that `XingHeader` now reports. The app's `TrackReader` does,
  and it could become an option of the reader.
* **M4A padding.** `MediaFoundationReader` leaves the encoder's silence on AAC files.
* **Opus files.** There is no managed reader. The app's `OpusFileReader` decodes with
  [Concentus](https://github.com/lostromb/concentus), and could become an `NAudio.Opus` package.
* **Tags.** `Id3v2Tag` gives the raw bytes of a tag, but not its title or artist. The app's `TagReader` reads the common ones
  from MP3, FLAC, Vorbis and Opus files.

Fixed since, each in its own pull request:

* `XingHeader` reads the encoder delay and padding, for playing albums without gaps (#1572).
* `Mp3FileReader.SilenceWhileScrubbing` turns off the silence after two quick seeks, which decoding ahead can't use (#1571).
* `Equalizer.GetResponse` says what the bands do together, for drawing a curve (#1573).
