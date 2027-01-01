# Test files

These are all made from a generated sine sweep, so nobody else has any rights to them. The sweep is
`0.5 * sin(2π(200t + 400t²))` in 16-bit stereo at 44.1 kHz, where `t` is the time in seconds. FFmpeg encoded them.

| File | Contents |
| --- | --- |
| `sweep-1.mp3` | Frames 0 to 20,122, LAME at 128 kbps, with ID3v2.4 tags |
| `sweep-2.mp3` | Frames 20,123 to 39,999, LAME at variable bitrate quality 4, with ID3v2.3 tags |
| `sweep-mono.mp3` | The same as the first, in mono at 22.05 kHz |
| `sweep.ogg` | The same as the first, in Ogg Vorbis |
| `sweep.flac` | The same as the first, in FLAC |
| `sweep.m4a` | The same as the first, in AAC, with a red picture, for its tags |
| `sweep.wma` | The same as the first, in WMA, for its tags |
