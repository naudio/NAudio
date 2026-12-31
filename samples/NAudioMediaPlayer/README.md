# NAudio Media Player

A music player for Windows. It is a work in progress: the playlist and playback are here, and a retro look, equalizer
and visualizations are on the way.

Drop files, folders or playlists on the window to begin, and double-click a track to play it. It plays MP3, FLAC, M4A,
AAC, WMA, Ogg Vorbis, Opus, WAV and AIFF files.

## The playlist

* Folders are searched for audio, along with the folders inside them.
* Drag tracks to change their order, and press Delete to remove them. Ctrl and Shift select more than one.
* **List** saves and opens M3U playlists. These are text files with the path of a track on each line. Tracks in or below
  the playlist's folder can move along with it.
* Shuffle plays every track once, without rearranging the list.
* A track that won't play has a warning sign that says why, and is skipped.
* Files that are only in the cloud aren't downloaded until you play them, so they have no name or length at first.

The list, volume and settings are kept in `%LocalAppData%\NAudioMediaPlayer`.

## Keys

| Key | Does |
| --- | --- |
| Z, X, C, V, B | Previous, play, pause, stop, next |
| Space | Play or pause |
| Left, Right | Move 5 seconds |
| Ctrl+Up, Ctrl+Down | Volume |
| S, R | Shuffle, loop |
| Enter | Play the selected track |
| Delete | Remove the selected tracks |
| Ctrl+O, Ctrl+Shift+O | Add files, add a folder |
| Ctrl+S | Save the playlist |

## How it works

`Engine/` has no UI code:

* `Player` is an `ISampleProvider` that never ends. A thread opens and decodes files about a second ahead, so a slow disk
  doesn't interrupt the music. Tracks with the same sample rate are joined before any resampling, so there is no gap
  between them.
* `GaplessInfo` finds the silence that an MP3 encoder added, and `TrackReader` leaves it out. M4A files still have theirs.
* `AudioFiles` chooses how to read each file: `Mp3FileReader` for MP3, `NAudio.Vorbis` for Ogg Vorbis, `OpusFileReader`
  for Opus, and `AudioFileReader` for the rest.
* `OpusFileReader` reads Ogg Opus files, using Concentus to decode them.
* `Playlist` makes a new `PlayOrder` whenever it changes, which the decoding thread uses to find the next track.

`WindowsOutput` plays through `WasapiPlayer`, and follows the default output when it changes.
