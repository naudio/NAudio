# NAudio Media Player

A small, retro music player for Windows, with an equalizer and visuals that move to the music.

Drop files, folders or playlists on the window to begin, and double-click a track to play it. It plays MP3, FLAC, M4A,
AAC, WMA, Ogg Vorbis, Opus, WAV and AIFF files.

## The windows

* Drag a window by its title. The other windows stick to the player, each other and the edges of the screen, and move with
  the player while they are docked. Drag the corner of the playlist or the visuals to resize them.
* Click the clock to show the time left.
* The picture comes from the file, or from an image such as `cover.jpg` or `folder.jpg` beside it.
* Press F1 for a list of the keys, or J to find a track by typing part of its name.

## The equalizer

Each slider turns part of the sound up or down by as much as 12 dB, and the display shows what they do together. The button
on the right has some ready-made sounds. **Auto** turns the preamp down to make room for whatever is boosted, so that it
doesn't distort. Moving the preamp yourself turns Auto off.

## The visuals

There are seven, from flames to a kaleidoscope. Press N or use the arrows to change between them, or turn on **Auto** to have
a new one every 25 seconds. Press F or double-click the picture to fill the screen, and Esc to come back.

They avoid sudden flashes: beats change the movement, at most three times a second.

## The playlist

* Folders are searched for audio, along with the folders inside them.
* Drag tracks to change their order, and press Delete to remove them. Ctrl and Shift select more than one.
* An album shows track numbers and titles, with the artists as well if there are several. A mixture shows artists, titles and
  albums. **Show**, in the **List** menu, can choose one of these for every list, or file names.
* Every list is kept, along with any changes, as you go. **Open** has the last 20, so you can go back to what you were
  playing before. Opening a folder or playlist starts a new list, and **Add** adds to this one.
* **List** can look in the folder again for new files. It doesn't bring back tracks that you removed.
* Lists are kept in the app's own folder. Your playlist files only change when you save over them.
* Right-click a track to show it in Explorer, or to play it next. Tracks that are waiting to play next have a number.
  Afterwards, the list carries on from where it was.
* The playlists you save are M3U files, which are text files with the path of a track on each line. Tracks in or below
  the playlist's folder can move along with it.
* Shuffle plays every track once, without rearranging the list.
* A track that won't play has a warning sign that says why, and is skipped.
* Files that are only in the cloud aren't downloaded until they are needed, so they have no name, length or picture at
  first. While one track plays, the next is downloaded.

The lists and settings are kept in `%LocalAppData%\NAudioMediaPlayer`.

## Settings

Press Ctrl+P, or the ≡ button.

* **Output** is what to play through: WASAPI, WASAPI exclusive, ASIO, WaveOut or DirectSound, and which device. It changes
  while the music plays. If a device won't open, the player says why and goes back to the last one.
* **Playing** can turn off downloading the next track early, and keeping the screen on for full screen visuals.
* **Register with Windows** adds the player to the Start menu, and to "Open with" for audio files and playlists. It also gives
  Windows a name to show in its media panel. It only affects your account, and **Unregister** takes it all out again.

There is only ever one player. Opening files from Explorer plays them in the one that is already open.

## Keys

| Key | Does |
| --- | --- |
| Z, X, C, V, B | Previous, play, pause, stop, next |
| Space | Play or pause |
| Left, Right | Move 5 seconds |
| Ctrl+Up, Ctrl+Down | Volume |
| S, R | Shuffle, loop |
| J | Find a track |
| Enter | Play the selected track |
| Q | Play the selected tracks next, or not |
| Delete | Remove the selected tracks |
| Ctrl+O, Ctrl+Shift+O | Add files, add a folder |
| H | Go back to another list |
| Ctrl+E | Show the current track in Explorer |
| Ctrl+S | Save the playlist |
| P, E, G | Show or hide the playlist, equalizer, visuals |
| N, F | Next visual, fill the screen |
| Ctrl+P | Settings |
| F1 | Show the keys |

The media keys on keyboards and headphones work from any window, and so do the buttons in Windows' own media panel.
There are also buttons under the preview that Windows shows when the mouse is over the player's taskbar icon.

## How it works

`Engine/` has no UI code:

* `Player` is an `ISampleProvider` that never ends. A thread opens and decodes files about a second ahead, so a slow disk
  doesn't interrupt the music. Tracks with the same sample rate are joined before any resampling, so there is no gap
  between them.
* `GaplessInfo` works out how much silence an MP3 encoder added, from NAudio's `XingHeader`, and `TrackReader`
  leaves it out. M4A files still have theirs.
* `AudioFiles` chooses how to read each file: `Mp3FileReader` for MP3, `NAudio.Vorbis` for Ogg Vorbis, `OpusFileReader`
  for Opus, and `AudioFileReader` for the rest.
* `OpusFileReader` reads Ogg Opus files, using Concentus to decode them.
* `TrackDownloader` fetches the next track if it is only in the cloud.
* `SavedLists` keeps the recent lists.
* `Playlist` makes a new `PlayOrder` whenever it changes, which the decoding thread uses to find the next track.
* `PlayerEqualizer` is NAudio's `GraphicEqualizer` with a preamp. `EqualizerCurve` gets what the bands do
  together from its `GetResponse`.
* `SpectrumMeter` uses `FftProcessor` to make the bars. `Player` remembers what it played, and `RecentAudio` works out
  which part is being heard now.

`Engine/Visuals/` has the visuals. `Visualizer` gives each one a `Picture` to draw on, which holds only brightness, and then
adds the colours. `VisualAudio` finds the bass, the beat and the waveform. `VisualizerView` runs it on another thread.

`Docking/` has the windows that stick together. `Snap` does the arithmetic, and `DockManager` moves the windows.

`Controls/` has the clock, scrolling title, spectrum, equalizer curve and sliders.

`NowPlaying` tells Windows what is playing, and gets the media keys. `TaskbarButtons` has the buttons for the taskbar.

`WindowsRegistration` does what an installer would, and `SingleInstance` passes files to the player that is already open.

`AudioOutput`, in [`samples/SharedAudio`](../SharedAudio), plays through `WasapiPlayer`, `AsioDevice`, `WaveOut` or
`DirectSoundOut`. Only exclusive mode and ASIO can need another sample rate, which it converts to.
