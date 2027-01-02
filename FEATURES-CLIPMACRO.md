# ClipMacro features

Every function of **ClipMacro** in [DeviceMacro](README.md), and what each does. It records, edits and converts sound clips, and everything happens on this computer.

Other lists: [DeviceMacro](FEATURES-DEVICEMACRO.md) · [Macro Recorder](FEATURES-MACRO-RECORDER.md) · [MacroPad](FEATURES-MACROPAD.md) · [ImageMacro](FEATURES-IMAGEMACRO.md) · [VideoMacro](FEATURES-VIDEOMACRO.md) · [SoundMacro](README.md#soundmacro) · [VoiceMacro](README.md#voicemacro) · [Supported devices](SUPPORTED-DEVICES.md)

![ClipMacro with three sounds open in tabs](docs/images/clipmacro.png)

**On this page**

- [All functions](#all-functions) · [Recording](#recording) · [Files, tabs and windows](#files-tabs-and-windows) · [Editing](#editing) · [Effects](#effects) · [Tracks](#tracks) · [Speech to text](#speech-to-text) · [The last 30 seconds](#the-last-30-seconds) · [Recording clips](#recording-clips) · [Recording settings](#recording-settings)

## All functions

| Function | What it does |
| --- | --- |
| Record | Records a microphone, or what an output plays, for up to an hour. |
| Pause | Pauses the recording or the clip that plays. Press it again to go on from the same place. |
| Stop | Stops the recording or the clip. |
| [Last 30 s](#the-last-30-seconds) | Opens what was heard just now, when it has been turned on. |
| Settings > General | Has the length, the format and the folder of the recordings, and **Record default**: what Record does when a sound is open already. |
| Settings > Audio | Has the input, mono or stereo, the sample rate, the volume boost and the output. |
| Settings > Audio > Test the level | Shows at once how loud the sound is before and after the volume boost, without recording. |
| Settings > Shortcuts | Has ClipMacro's own keys for recording, playing, pausing and stopping. |
| File > Open | Opens a sound, or takes the sound out of a video. A file can also be dragged to the window. |
| File > Save, Save as, Export as | Save over the open file, or make a new WAV, MP3, M4A or FLAC file. |
| File > Convert files to | Converts many sounds or videos at once. |
| File > Metadata | Changes the title, artist, album, track, year, genre and comment of the file. |
| File > [Speech to text](#speech-to-text) | Writes down what is said in a recording, with the times. |
| Opening after a crash | Work that was not saved can be opened again after a crash or a power cut. |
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
| View > Show frequencies | Shows the sound as colors, low sounds at the bottom and high ones at the top. |
| [Track](#tracks) | Puts music, speech and recordings on tracks of their own, and music gets quieter under speech. |
| Selection tool (F1) | Selects a part of the sound. |
| Envelope tool (F2) | Changes the volume over time with points on the curve. |
| Stretch tool (F3), Effect > Change speed | Make the sound slower or faster. |
| Fade in, Fade out | Bring the sound up from silence, or down to it. |
| Effect > Volume boost | Makes a quiet clip louder without breaking it up. |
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
| Voice changer | Makes a voice higher or lower, a robot, an echo, a radio or backwards. |
| Preview in an effect | Plays a few seconds with the effect before it is used. |
| Separate vocals | Takes the singing out of a song. Keep the vocals or the background. |
| [Recording clips](#recording-clips) from a button or macro | Starts and stops a recording without opening ClipMacro. |
| Sound activated | Records only while there is sound. |
| Settings > Audio > Volume boost | Records quiet sound louder, by as much as you choose. |

## Recording

- **Record** records the chosen microphone, or what an output plays, for up to an hour. It goes on while another window is in front. A device's button or a macro can start and stop it too, see [Recording clips](#recording-clips).
- The recording is not saved by itself. It stays open until you save it, and closing it asks first. While it is recorded there is a WAV file in the folder of the clips, so that nothing is lost if something goes wrong.
- **Pause** stops the recording or the clip for a while, and stays down until you go on. Pause, **Record** or **Play** goes on from where it was, and **Stop** ends it. What is heard during the pause is not recorded.
- **When a sound is open already**, Record asks what to do:
  - save and close it, or close it without saving
  - record in a new tab or a new window
  - record on a new [track](#tracks) under the sound
  - add the new recording at the start, at the cursor or at the end
- **Settings > General > Record default** can choose one of these for good, or Cancel, which records nothing while a sound is open. Recordings for SoundMacro do not ask.
- One channel can be 60 minutes and two channels 30 minutes long.

### Shortcuts for recording and playing

- **Settings > Shortcuts** has **Record / Pause**, **Record / Stop**, **Play / Pause**, **Play / Stop**, **Record**, **Play**, **Stop** and **Pause**. All are empty until you set them, and they are on the home page in **Settings > Shortcuts > ClipMacro** too.
- They work while ClipMacro is open or records, also inside another program, which does not get the key then.
- With several windows they are for the one that you used last, but Stop and Pause also reach what goes on in another one.
- When a key is used for something else already, a window asks whether to swap them or to unbind the other one.

## Files, tabs and windows

- **An empty tab** has big buttons for recording, opening and pasting, and the sounds that you had open before.
- **File > Open** (Ctrl+O) opens WAV, MP3, FLAC, OGG, M4A, AAC and WMA files, and takes the sound out of videos: MP4, M4V, MOV, MKV, WEBM, AVI and WMV. Windows reads them, so a rare kind of video may not open. The video is not changed.
- **Drag a file** here from a folder. When a sound is open already, the file is added to it at the place where you drop it, and what comes after moves later. Several files go one after another. Files dropped on the tabs open in tabs of their own.
- **Tabs** show the sounds that are open, each with a small picture and its name, and a star when it has changes that are not saved.
  - **+** (Ctrl+T) opens an empty one, and Ctrl+Tab goes to the next.
  - The cross or the middle mouse button closes a tab. The button below the cross takes the sound to a window of its own, with its changes and its Undo.
  - Tabs can be dragged into another order. They stay on one row, and the mouse wheel moves it when they don't fit.
  - While something is recorded, the other tabs wait.
- **File > Close** (Ctrl+W), or the cross on the tab or on the corner of the sound's box, closes the sound. If it has changes that are not saved, it asks whether to save them, and **Save as** there lets you choose the place. When it was the only tab, Undo brings the sound back.
- **File > New window** (Ctrl+N) opens another ClipMacro with a sound of its own, as many as you want. What you copy or cut in one can be pasted in the others.
- **File > Save** (Ctrl+S) saves over the open file, **Save as** (Ctrl+Shift+S) lets you choose the place, name and file type, and **Export as** makes a new WAV, MP3, M4A or FLAC file.
- **Convert files to** makes copies of many sounds or videos of any length at once, beside the originals, and replaces nothing.
- **File > Metadata** changes the title, artist, album, track, year, genre and comment that are saved in the file. If the sound has not been changed, only these are written, so an MP3 file loses no quality. Converting keeps them, and a cover picture too, except that WAV shows it only in some programs.
- **Make a macro** makes a macro that plays the clip. Choose it for any button.
- Quit at the clock, an update and a restored backup ask about sounds that are not saved. Shutting down Windows does not ask, so save before it.
- **After a crash or a power cut** a bar at the top of ClipMacro tells which sounds were not saved, and **Open** brings them back with their tracks and labels. **Delete** throws them away. The copies are on this computer, are written a few seconds after an edit, and are deleted when the sound is saved or closed.

## Editing

The menus at the top have everything. The buttons below them have what is used most.

- **The curve** has two shades: the light one is how loud the sound is on average, and the dark one its peaks. While it plays, the part that has been heard is lighter.
- **Selecting:** drag over the curve to select a part. Shift and a click moves an end of the selection. The times at the bottom can also be written.
- **Zooming:** Ctrl and the mouse wheel zoom, and the wheel alone moves sideways.
- **Playing:** **Play** plays everything from the start, and **Selection** only what is selected. **Space** plays the selection, or from the cursor when nothing is selected, and pauses. The next Space goes on from the same place. The shortcut **Play** plays the same part.
- **Who hears it:** only you. The second output, which others in a call may hear, is left out. **ClipMacro plays on** in the audio settings chooses another output for it.
- **Cut** (Ctrl+X), **Copy** (Ctrl+C), **Paste** (Ctrl+V) and **Delete** work also from one sound to another. **Keep only selection** takes the rest away. **Undo** is Ctrl+Z and **Redo** Ctrl+Y.
- **Edit > Add silence** puts as many seconds of silence as you want before the start, after the end or at the cursor.
- **Labels:** **Edit > Add label** (Ctrl+B) puts a text or a comment at the cursor or over the selection. They show below the curve and move along when the sound is edited. A click selects their place, and a double click changes or deletes one. They are saved beside the sound in a text file that Audacity can open too.
- **View > Show clipping** shows in red where the sound is too loud and breaks up. It can be turned off.
- **View > Show frequencies** shows the sound as colors. Time goes from left to right, low sounds are at the bottom and high ones at the top, and a brighter color is louder. Hum is a steady line at the bottom and a whistle a thin line higher up. The mouse shows the frequency under it. Selecting and editing work as on the curve.
- **Envelope tool** (F2): click the curve to make points, and drag them up for louder, at most +6 dB, or down to silence. A right click takes a point away, and **Clear envelope** all of them. The points can be moved until you make another edit. The **Selection tool** (F1) goes back to selecting.
- **Stretch tool** (F3): drag the end of the sound's box. Longer makes the sound slower, shorter makes it faster. **Effect > Change speed** does it with a number, also for only the selection. The pitch stays the same, unless **Keep the pitch** is turned off there.

### Effects

They change the selection, or everything when nothing is selected.

**Preview** is in the effects that ask something first, except Separate vocals. It plays at most a few seconds with the effect, and nothing is changed before **Apply**. Move a slider while it plays, and you hear the new choice at once.

| Effect | Good to know |
| --- | --- |
| Fade in, Fade out | One second long without a selection. |
| Effect > Volume boost | Makes a quiet clip louder without breaking it up. |
| Auto normalize | Sets a clip to a good loudness (-14 LUFS, as in music services), so clips done with it sound equally loud. |
| Normalize, Change volume | As loud as it goes, or by a number. |
| Bass boost, Equalizer | The equalizer has five bands and ready-made choices. |
| Reduce noise | Takes away steady noise such as a fan, hum or hiss. If the quietest moments are not only noise, select a spot that is and use it as the sample. |
| Remove hum | For the low hum of the mains (50 or 60 Hz and its multiples). It finds the frequency by itself and hardly touches anything else. |
| Remove reverb | Works best on speech, and does not take all of the echo away. |
| Remove breaths | Makes the breaths between the words as quiet as the room. The length stays the same. |
| Remove silence | Shortens the silent parts that are longer than you choose. Also a button in the top bar. |
| Remove clicks and crackle | For clicks and pops, and crackle such as on an old record. |
| Separate vocals | Keep the vocals or the background, save both as files, or put both on tracks. |
| Voice changer | **Higher or lower** keeps the speed, **Robot**, **Echo** and **Radio** have a strength or a pace, and **Backwards** turns the sound around. The length stays the same. |

**Separate vocals** downloads a network of 67 MB from GitHub the first time, and after that it works without the internet. The song is not sent anywhere. A whole song can take a few minutes, and **Stop** ends it. Some of the music can still be heard in the vocals.

## Tracks

Tracks are heard together, such as speech and the music under it. There can be six.

- **Track > Add a track from a file** puts a sound under the open one. **Record on a new track** records from the cursor on, and **Selection to a new track** moves the selected part to a track of its own at the same time.
- **Each track** has its volume, **Mute**, its name and its place in time at its left end. Click a track to choose it. Cutting, effects and labels are for the chosen track, and **Play** plays them all.
- **Quieter under speech** is for the music: it goes down by itself while another track is heard, and comes back after it. **Track > How much quieter under speech** chooses by how much. It is 12 dB at first.
- **Saving** makes a ClipMacro file (.clipmacro), which keeps the tracks apart. **Save as** and **Export as** a WAV, MP3, M4A or FLAC file have all the tracks together in one sound.

## Speech to text

**File > Speech to text** writes down what is said in the open sound, in the selection or in a recording that you choose, with the time of each part.

- It uses the same speech model as VoiceMacro, in English or Finnish, on this computer. The recording is not sent anywhere. The first use downloads the model (490 MB) from GitHub, unless VoiceMacro has it already.
- A recording that is opened only for its text can be up to six hours long. **Stop** ends the writing, and what was written by then is shown.
- The text can be copied, saved as a text file or as subtitles (SRT) for a video, or added to the sound as labels.
- Names, numbers and unclear speech can go wrong, so check the text before you use it.

## The last 30 seconds

ClipMacro can keep what was just heard, so that you can save it afterwards.

- It is off until you turn it on with **Last 30 s** or in **Settings > Audio > Keep the last 30 seconds**. The sound is then kept only in the memory, never on the disk, and it is gone when you turn this off or quit.
- **Last 30 s** opens it in ClipMacro, where it can be edited and saved.
- **Save the last 30 seconds** saves it straight to the folder of the clips. It is a shortcut (**Settings > Shortcuts**), a choice in the menu of every button, and a step of macros, and works while another program is in front.
- It keeps what the computer plays, unless **Keep the sound of** has another device, such as a microphone.

## Recording clips

Clips can be recorded from a button or a macro, without opening ClipMacro.

### From a button

The menu of every button has these under **ClipMacro**:

| Choice | What it does |
| --- | --- |
| Start / stop recording | The first press starts, and the next one stops. A clip can also end by itself after a time that you set, such as 10 seconds. |
| Start / pause recording | The first press starts, the next one pauses, and the one after that goes on with the same recording. |
| Start recording | Starts, or goes on with a paused recording. |
| Pause recording, Stop recording | For one device, or for every recording that is running. |

Choosing one opens its settings: the device, and for the ones that stop a recording, what happens to it then.

### In a macro

**Audio > Record sound** has the same settings in each step.

- **Start**, **Pause** or **Stop**. **Start** goes on with a paused recording in the same file, and **Stop** also ends a paused one. Steps with **Start / Stop** or **Start / Pause** from an older version still work.
- **Record from** chooses the device: a microphone, or what an output plays. Many devices can be recorded at the same time, each with a button or a step of its own. **Pause** and **Stop** are for one device, or for every recording that is running.

### When the recording ends

| Choice | What happens |
| --- | --- |
| Open ClipMacro | Opens the finished recording. It is not saved until you save it, and closing the window asks about that first. |
| Save file | Saves it ready in the folder that you choose, as WAV, MP3, M4A or FLAC. If the file can't be made, the recording stays as a WAV file in the folder of the clips. |
| Save file and open ClipMacro | Saves the file first, and then opens it. |

- **Cleaning:** each of these can first normalize the recording and remove hum, breaths, silence, and clicks and crackles. In ClipMacro, **Undo** brings it back as it was.
- **Open in** chooses a **New window** for each recording, or a **Tab** in the ClipMacro window that was opened last. When only the main window is open, a tab gets a new window too. You can start another recording while the earlier ones stay open.
- **Open as minimized** leaves the window waiting on the taskbar, so it does not come in front of a game.
- **Stop all macros** and quitting DeviceMacro also stop the recording and save it. A clip can be one hour long.
- A clip of a button that was set in version 0.38 or older is saved in the folder of the clips as WAV or MP3, and is open in ClipMacro when you go there, unless a sound with unsaved edits is open. While it is recorded, a sound that is open in ClipMacro stays in sight.

## Recording settings

They are both in ClipMacro and on the home page.

| Setting | What it does |
| --- | --- |
| Input | The same device as the audio input, another microphone, or what an output plays. |
| Mono or stereo, sample rate | From 16000 to 96000 Hz. |
| Length, file format, save location | In **Settings > General** in ClipMacro. Without a choice the folder is `DeviceMacro clips` in your Music folder. |
| Play the latest clip | Plays the newest clip in that folder on the outputs that other sounds use. |
| Sound activated | Records only while it is louder than the level you set, from -60 to 0 dB, and leaves the quiet moments out. A little is kept before and after each sound, so that words are not cut. A set length counts only what is recorded. |
| Volume boost | Records the sound louder, from 0 to +40 dB. |
| Test the level | Shows, without recording, how loud the sound is before and after the boost. |

**Volume boost**

- It works in ClipMacro and from buttons and macros. A new value is used from the next recording on.
- Quiet sound, such as music in the background, rises by all of it. Loud sounds are held back so that they do not break up, and the music gets quieter for a moment after them. Noise gets louder too.
- The level of **Sound activated** is measured before the boost.

**Test the level**

- Play the sound and move the slider: the meters follow at once. It says if the boost works and if the recording would still be quiet.
- The device is listened to only until you stop the test or leave the settings, and nothing is saved.
- While ClipMacro records with a boost, the text beside the meters at the bottom tells the same two levels.
