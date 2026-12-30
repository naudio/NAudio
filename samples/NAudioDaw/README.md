# NAudio DAW

A small multitrack recorder for Windows. Record a few parts over each other, tidy them up, mix them and export a
WAV file.

Drop audio files on the timeline to begin, and press **Play** (or Space). Any format that `AudioFileReader` can read
will do.

## Editing

* Drag a clip to move it, along its track or on to another. Drag its edges to trim it, and the dots at its top corners
  to fade it in and out. Overlapping clips are mixed together, so two fades make a crossfade.
* Edges and clips snap to the beats. Choose the size of the steps with **Snap to**, or hold Alt to move freely.
* **S** splits the selected clip at the playhead, or every clip there if none is selected. **Ctrl+D** duplicates it and
  **Delete** removes it.
* Hold Ctrl while dragging a clip to leave it where it is and drag a copy. **Ctrl+C** copies the selected clip,
  **Ctrl+X** cuts it, and **Ctrl+V** pastes at the playhead, on the track it came from.
* Right-click a clip and choose **Repeat every** to add copies at regular steps, such as a snare on beats 2 and 4. They
  fill the loop range if there is one, or carry on to the end of the project.
* Copies all share one audio file.
* Double-click a clip, or press F2, to rename it. Its file keeps its own name.
* Ctrl and the mouse wheel zoom in and out, Shift and the wheel scroll, and **F** shows the whole project.
* Everything can be undone, including the mixer. Your audio files are never changed.

## Looping

Drag along the bar numbers above the tracks to choose a range, and it plays over and over. Drag either end to change it,
and use **Loop** (or L) to switch it off and on. Recording and exporting ignore it.

## Recording

Recording needs an ASIO driver. Without one, you can still play, edit and mix.

1. Press **Audio** and choose the driver.
2. Add a track, choose its input, and arm it with the round button.
3. Press **Record** (or R). After a bar of count-in, the armed tracks record while the others play.

Each recording is moved earlier by the latency that the driver reports, so that it lines up with what you played along
to. If yours are still early or late, correct it in the **Audio** panel. To check, connect an output to an input and
record another track.

**In** plays a track's input through its effects. Most interfaces can do this themselves with less delay, so it is off
to begin with.

## Mixer

Press **Mixer** (or M) for a strip for each track, with a fader, a level meter and how much to send to the reverb and
delay. They share one of each. The delay follows the tempo.

**+ Effect** adds an EQ, compressor, gate, saturation, chorus or limiter to a track. Click an effect to change its
settings, order or to remove it, and its green light to switch it off and on.

The whole mix goes through a limiter, so that it doesn't clip.

## Projects

A project is a folder, with a `.daw` file in JSON and an `Audio` folder for its recordings. WAV files that you import
stay where they are if they are already at the project's sample rate. Anything else is converted and put in the `Audio`
folder.

Until you save, a new project is kept in `%LocalAppData%\NAudioDaw`, and is offered to you again if the app closes
unexpectedly. Deleting a clip doesn't delete its recording. **File > Clean up unused recordings** lists the ones that
nothing uses, and moves them to the Recycle Bin.

**File > Export mix** saves a 24-bit WAV file, which goes on after the last clip until the reverb and echoes have died
away.

## How it works

`Engine/` has no UI code:

* `Project` holds everything as immutable records. Each edit makes a new one, so `UndoHistory` only has to keep the old
  ones, and the audio thread can carry on with one while the next is made.
* `ProjectPlayer` is an `ISampleProvider` that plays a project. A disk thread opens files and loads audio ahead of time.
  It hands over each edit only once it has what is needed to play it, so the audio thread never waits or allocates.
* `Mixer` mixes the clips, effects, sends and levels. The player and `ProjectExporter` both use it, so they sound the
  same. It fades between the old and new sound whenever something changes, to avoid clicks.
* `EffectCatalog` sets up the library's effects, and `EffectUnit` runs one. `TrackChain` keeps tracks in time with each
  other when an effect looks ahead and so comes out late. The reverb and delay are each on a `SendBus`.
* `LiveAudio` plays and handles the inputs together, for `AsioDevice` in duplex mode.
* `Recorder` writes recordings to disk as they arrive, so that a crash loses very little.

Without an ASIO driver, playback uses `WasapiPlayer`.
