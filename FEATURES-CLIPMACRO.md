# ClipMacro features

Every function of **ClipMacro** in [DeviceMacro](README.md), and what each does. It records, edits and converts sound clips, and everything happens on this computer.

Other lists: [DeviceMacro](FEATURES-DEVICEMACRO.md) · [Macro Recorder](FEATURES-MACRO-RECORDER.md) · [ImageMacro](FEATURES-IMAGEMACRO.md) · [VideoMacro](FEATURES-VIDEOMACRO.md) · [SoundMacro](README.md#soundmacro) · [VoiceMacro](README.md#voicemacro) · [Supported devices](SUPPORTED-DEVICES.md)

**On this page**

- [All functions](#all-functions) · [How they work](#how-they-work) · [Recording clips](#recording-clips)

## All functions

| Function | What it does |
| --- | --- |
| Record | Records a microphone, or what an output plays, for up to an hour. |
| Pause | Pauses the recording or the clip that plays. Press it again to go on from the same place. |
| Stop | Stops the recording or the clip. |
| Settings > General | Has the length, the format and the folder of the recordings, and **Record default**: what Record does when a sound is open already. |
| Settings > Audio | Has the input, mono or stereo, the sample rate, the volume boost and the output. |
| Settings > Audio > Test the level | Shows at once how loud the sound is before and after the volume boost, without recording. |
| Settings > Shortcuts | Has ClipMacro's own keys for recording, playing, pausing and stopping. |
| File > Open | Opens a sound, or takes the sound out of a video. A file can also be dragged to the window. |
| File > Save, Save as, Export as | Save over the open file, or make a new WAV, MP3, M4A or FLAC file. |
| File > Convert files to | Converts many sounds or videos at once. |
| File > Metadata | Changes the title, artist, album, track, year, genre and comment of the file. |
| Tabs | Keep many sounds open at once, each with its own picture, name and Undo. |
| Own window button of a tab | Takes the sound to a window of its own. |
| Cross of a tab or of the sound's box | Closes the sound. Changes that are not saved are asked about first. |
| File > New tab | Opens an empty tab for another sound. |
| File > New window | Opens another ClipMacro with a sound of its own. |
| Make a macro | Makes a macro that plays the clip. |
| Play, Selection | Play everything, or only the selected part. |
| Cut, Copy, Paste, Delete | Edit the selected part, also from one sound to another. |
| Keep only selection | Takes everything else away. |
| Undo, Redo | Take back an edit, or do it again. |
| Add silence | Adds silence before the start, after the end or at the cursor. |
| Edit > Add label | Puts a text or a comment at a place of the sound. |
| View > Show clipping | Shows in red where the sound is too loud and breaks up. |
| Selection tool (F1) | Selects a part of the sound. |
| Envelope tool (F2) | Changes the volume over time with points on the curve. |
| Stretch tool (F3), Effect > Change speed | Make the sound slower or faster. |
| Fade in, Fade out | Bring the sound up from silence, or down to it. |
| Volume boost | Makes a quiet clip louder without breaking it up. |
| Auto normalize | Sets the clip to a good loudness by itself. |
| Normalize | Makes the clip as loud as it goes. |
| Change volume | Changes the volume by a number. |
| Bass boost, Equalizer | Make the low sounds stronger, or change five bands of the sound. |
| Reduce noise | Takes away steady noise, such as a fan or hiss. |
| Remove hum | Takes away the low hum of the mains. |
| Remove reverb | Makes the echo of a room quieter. |
| Remove breaths | Makes the breaths between words quiet. |
| Remove silence | Shortens long silent parts. |
| Remove clicks and crackle | Takes away clicks, pops and crackle. |
| Separate vocals | Takes the singing out of a song. Keep the vocals or the background. |
| [Recording clips](#recording-clips) from a button or macro | Starts and stops a recording without opening ClipMacro. |
| Sound activated | Records only while there is sound. |
| Volume boost | Records quiet sound louder, by as much as you choose. |

## How they work

- **Record** records the chosen microphone, or what an output plays, for up to an hour. It goes on while another window is in front. A device's button or a macro can start and stop it too, see [Recording clips](#recording-clips). **Settings > Audio** has the input, mono or stereo, the sample rate and the volume boost, and **Settings > General** has the length, the format and the folder. The recording is not saved by itself: it stays open until you save it, and closing it asks first. If a sound is open already, Record asks first what to do: save and close it, close it without saving, record in a new tab or a new window, or add the new recording at the start, at the cursor or at the end. **Settings > General > Record default** can choose one of these for good, or Cancel, which records nothing while a sound is open. Recordings for SoundMacro do not ask. While it is recorded there is a WAV file in the folder of the clips, so that nothing is lost if something goes wrong.
- **Pause** stops the recording or the clip for a while, and stays down until you go on. Pause again goes on with the same recording, or with the clip from where it was. **Record** and **Play** go on too, and **Stop** ends it. What is heard during the pause is not recorded.
- **Settings > Shortcuts** has **Record / Pause**, **Record / Stop**, **Play / Pause**, **Play / Stop**, **Record**, **Play**, **Stop** and **Pause**. All are empty until you set them, and they are on the home page in **Settings > Shortcuts > ClipMacro** too. They work while ClipMacro is open or records, also inside another program, which does not get the key then. With several windows they are for the one that you used last, but Stop and Pause also reach what goes on in another one. Play plays the selection, or from the cursor when nothing is selected, as Space does. When a key is used for something else already, a window asks whether to swap them or to unbind the other one.
- The menus at the top have everything. The buttons below them have what is used most.
- **File > Open** (Ctrl+O) opens WAV, MP3, FLAC, OGG, M4A, AAC and WMA files, and takes the sound out of videos: MP4, M4V, MOV, MKV, WEBM, AVI and WMV. Windows reads them, so a rare kind of video may not open. The video is not changed.
- Or drag a file here from a folder. When a sound is open already, the file is added to it at the place where you drop it, and what comes after moves later. Several files go one after another.
- **Tabs** beside the menus show the sounds that are open, each with a small picture and its name, and a star when it has changes that are not saved. **File > Open** and files dropped on the tabs open in tabs of their own. The cross closes a tab, and so does the middle mouse button. The button below the cross takes the sound to a window of its own, with its changes and its Undo. Tabs can be dragged into another order. They stay on one row: the mouse wheel moves it when they don't fit. **+** (Ctrl+T) opens an empty one, and Ctrl+Tab goes to the next. While something is recorded, the other tabs wait.
- **File > Close** (Ctrl+W), or the cross on the tab or on the corner of the sound's box, closes the sound that is open. If it has changes that are not saved, it asks whether to save them, and **Save as** there lets you choose the place. When it was the only tab, Undo brings the sound back.
- **File > New window** (Ctrl+N) opens another ClipMacro with a sound of its own, as many as you want. What you copy or cut in one can be pasted in the others.
- **File > Metadata** changes the title, artist, album, track, year, genre and comment that are saved in the file. If the sound has not been changed, only these are written, so an MP3 file loses no quality. Converting keeps them, and a cover picture too, except that WAV shows it only in some programs.
- Drag over the curve to select a part. Ctrl and the mouse wheel zoom, and the wheel alone moves sideways. Shift and a click moves an end of the selection. The times at the bottom can also be written.
- **Labels**: **Edit > Add label** (Ctrl+B) puts a text or a comment at the cursor or over the selection. They show below the curve and move along when the sound is edited. A click selects their place, and a double click changes or deletes one. They are saved beside the sound in a text file that Audacity can open too.
- **View > Show clipping** shows in red where the sound is too loud and breaks up. It can be turned off.
- **Play** plays everything from the start, and **Selection** only what is selected. **Space** plays the selection, or from the cursor when nothing is selected, and pauses. The next Space goes on from the same place. Only you hear it: the second output, which others in a call may hear, is left out. **ClipMacro plays on** in the audio settings chooses another output for it.
- **Cut** (Ctrl+X), **Copy** (Ctrl+C), **Paste** (Ctrl+V) and **Delete** work also from one sound to another. **Keep only selection** takes the rest away. **Undo** is Ctrl+Z and **Redo** Ctrl+Y.
- **Edit > Add silence** puts as many seconds of silence as you want before the start, after the end or at the cursor.
- The tools in the **Effect** menu change the selection, or everything when nothing is selected:
  - **Fade in** and **Fade out**. Without a selection they are one second long.
  - **Volume boost** makes a quiet clip louder without breaking it up. **Auto normalize** sets a clip to a good loudness by itself (-14 LUFS, as in music services), so clips done with it sound equally loud. **Normalize** makes it as loud as it goes, and **Change volume** changes it by a number.
  - **Bass boost** and **Equalizer**, with five bands and ready-made choices.
  - **Reduce noise** takes away steady noise such as a fan, hum or hiss. If the quietest moments are not only noise, select a spot that is and use it as the sample.
  - **Remove hum** takes away the low hum of the mains (50 or 60 Hz and its multiples). It finds the frequency by itself and hardly touches anything else.
  - **Remove reverb** makes the echo of a room quieter. It works best on speech, and it does not take all of the echo away.
  - **Remove breaths** makes the breaths between the words as quiet as the room. The length stays the same.
  - **Remove silence**, which is also a button in the top bar, shortens the silent parts that are longer than you choose.
  - **Remove clicks and crackle** takes away clicks and pops, and crackle such as on an old record.
- **Effect > Separate vocals** takes the singing out of a song. Keep the vocals or the background, or save both as files. The first time it downloads a network of 67 MB from GitHub, and after that it works without the internet. The song is not sent anywhere. A whole song can take a few minutes, and **Stop** ends it. Some of the music can still be heard in the vocals.
- The **Envelope tool** (F2) changes the volume over time. Click the curve to make points, and drag them up for louder, at most +6 dB, or down to silence. A right click takes a point away, and **Clear envelope** all of them. The points can be moved until you make another edit. The **Selection tool** (F1) goes back to selecting.
- The sound is in a box that shows where it starts and ends. With the **Stretch tool** (F3), drag the end of the box: longer makes the sound slower, shorter makes it faster. **Effect > Change speed** does it with a number, also for only the selection. The pitch stays the same, unless **Keep the pitch** is turned off there.
- **File > Save** (Ctrl+S) saves over the open file, **Save as** (Ctrl+Shift+S) lets you choose the place, name and file type, and **Export as** makes a new WAV, MP3, M4A or FLAC file. **Convert files to** does the same for many sounds or videos of any length at once, beside the originals, and replaces nothing.
- **Make a macro** makes a macro that plays the clip. Choose it for any button.
- One channel can be 60 minutes and two channels 30 minutes long.
- Quit at the clock, an update and a restored backup ask about sounds that are not saved. Shutting down Windows does not ask, so save before it.

## Recording clips

The menu of every button has these under **ClipMacro**:

- **Start / stop recording**: the first press starts, and the next one stops the recording. A clip can also end by itself after a time that you set, such as 10 seconds.
- **Start / pause recording**: the first press starts, the next one pauses, and the one after that goes on with the same recording.
- **Start recording**, **Pause recording** and **Stop recording** do only the one, for buttons of their own. Start goes on with a paused recording, and Pause and Stop are for one device, or for every recording that is running.

Choosing one opens its settings: the device, and for the ones that stop a recording, what happens to it then. In a macro, **Audio > Record sound** has the same settings in each step:

- In a macro, **Start**, **Pause** or **Stop**. **Start** goes on with a paused recording in the same file, and **Stop** also ends a paused one. Steps with **Start / Stop** or **Start / Pause** from an older version still work.
- **Record from** chooses the device: a microphone, or what an output plays. Many devices can be recorded at the same time, each with a button or a step of its own. **Pause** and **Stop** are for the recording of one device, or for every recording that is running.
- **Open ClipMacro** opens the finished recording in ClipMacro, and you can start another one while the earlier ones stay open. **Open in** chooses a **New window** for each recording, or a **Tab** in the ClipMacro window that was opened last. When only the main window is open, a tab gets a new window too. It can also normalize the recording and remove hum, breaths, silence, and clicks and crackles when it opens. **Undo** brings the recording back as it was. It is not saved until you save it, and closing the window asks about that first.
- **Open as minimized**, when ClipMacro opens, leaves the window waiting on the taskbar, so it does not come in front of a game.
- **Save file** saves it ready in the folder that you choose, as WAV, MP3, M4A or FLAC. Before that it can normalize it and remove hum, breaths, silence, and clicks and crackles. If the file can't be made, the recording stays as a WAV file in the folder of the clips.
- **Save file and open ClipMacro** does both: the file is saved first, and then it opens.

A clip of a button that was set in version 0.38 or older is saved in the folder of the clips as WAV or MP3, and is open in ClipMacro when you go there, ready to be edited, unless a sound with unsaved edits is open. While it is recorded, a sound that is open in ClipMacro stays in sight.

- **Settings > Audio**, both in ClipMacro and on the home page, chooses what is recorded: the same device as the audio input, another microphone, or what an output plays. Mono or stereo and the quality (sample rate, 16000 to 96000 Hz) are there too. The length, the file format and the save location of the clips are in **Settings > General** in ClipMacro, and in the same place on the home page. Without a choice it is `DeviceMacro clips` in your Music folder.
- **Play the latest clip**, in the same places, plays the newest clip in that folder on the outputs that other sounds use.
- **Sound activated** records only while it is louder than the level you set, from -60 to 0 dB, and leaves the quiet moments out. A little is kept before and after each sound, so that words are not cut. A set length counts only what is recorded.
- **Volume boost** records the sound louder, from 0 to +40 dB, in ClipMacro and from buttons and macros. Quiet sound, such as music in the background, rises by all of it. Loud sounds are held back so that they do not break up, and the music gets quieter for a moment after them. Noise gets louder too. The level of **Sound activated** is measured before the boost. A new value is used from the next recording on.
- **Test the level**, under Volume boost in the same settings, shows without recording how loud the sound is before and after the boost, and says if the boost works and if the recording would still be quiet. Play the sound and move the slider: the meters follow at once. The device is listened to only until you stop the test or leave the settings, and nothing is saved. While ClipMacro records with a boost, the text beside the meters at the bottom tells the same two levels.
- **Stop all macros** and quitting DeviceMacro also stop the recording and save it. A clip can be one hour long.
