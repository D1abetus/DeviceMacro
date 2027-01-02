# VideoMacro features

Every function of **VideoMacro** in [DeviceMacro](README.md), and what each does. It cuts and joins videos, adds texts, images and music to them, and makes a finished MP4 video. Everything happens on this computer: there is no account and no watermark, and nothing is sent anywhere. Only captions need a download, once.

Other lists: [DeviceMacro](FEATURES-DEVICEMACRO.md) · [Macro Recorder](FEATURES-MACRO-RECORDER.md) · [MacroPad](FEATURES-MACROPAD.md) · [ClipMacro](FEATURES-CLIPMACRO.md) · [ImageMacro](FEATURES-IMAGEMACRO.md) · [SoundMacro](README.md#soundmacro) · [VoiceMacro](README.md#voicemacro) · [Supported devices](SUPPORTED-DEVICES.md)

![A video open in VideoMacro with its tracks below](docs/images/videomacro.png)

**On this page**

- [All functions](#all-functions) · [How they work](#how-they-work) · [Recording the screen](#recording-the-screen) · [Captions](#captions) · [Keys](#keys)

## All functions

| Function | What it does |
| --- | --- |
| Add files | Adds videos, images and sounds to the timeline. They can also be dragged to the window. |
| Text | Writes on the video. It has ready looks, fonts, colors, an edge, a box and a shadow. |
| Color | Adds a piece of one color, such as behind a title. |
| Record the screen | Makes a video of a screen, a window or an area with its sound, and opens it here. More in [Recording the screen](#recording-the-screen). |
| Add > Captions from speech | Writes what is said in the video at the right moments. More in [Captions](#captions). |
| Edit > All captions | Shows the captions under each other, for correcting or deleting them. |
| File > New | Makes an empty project: landscape, portrait, square or a size of your own. |
| File > Open | Opens a project, or makes a new one of videos. |
| File > Save, Save as | Keep the project (.videomacro), so that you can go on with it later. |
| File > Export video | Makes the finished MP4 video. Choose the size, the quality and the frames per second, or only a part of the project. |
| Export video > YouTube, TikTok, Discord | Ready choices for each. TikTok gets an upright video, and Discord a file of at most the megabytes that you choose. |
| File > Save the captions | Saves the captions as an SRT file, such as for YouTube. |
| File > Export only the sound | Saves the sound of the project as MP3, WAV or M4A. |
| File > Save this picture | Saves what shows at the line as an image. |
| Tabs, New window | Keep many projects open at once, each with its own Undo. |
| Undo, Redo | Take back an edit, or do it again. |
| Cut, Copy, Paste, Duplicate, Delete | Work with the chosen pieces, also from one project to another. |
| Split | Cuts the piece in two at the line. |
| Split everything | Cuts also the layers and the sounds. |
| Cut away the beginning, Cut away the end | Shorten the piece up to the line. |
| Ends of a piece | Drag them to make the piece shorter or longer. |
| Speed | Plays a piece from four times slower to four times faster. The pitch of the sound stays. |
| Transitions | Fade, through black, through white, slide, wipe and zoom between two pieces. Click the yellow sign between them. |
| Volume, Mute, Fade in, Fade out | Change the sound and the picture of a piece. |
| Place, size and turn | Drag a picture or a text in the preview. Its corners change the size and the handle above it turns it. |
| Opacity, Mirror, Fill the whole video | Change how a picture shows. |
| Cut the edges | Takes away the sides of a picture. |
| Movement and zoom | Moves, zooms and turns the picture from one place to another while the piece plays. |
| Green background | Takes a color away, so that what is under shows through. |
| Colors | Has ready looks, and light, contrast, colors and warmth. |
| Move to a layer, Move to the main row | Puts a picture on top of the others, or back between them. |
| Mute or unmute | Takes the sound of a piece away, or brings it back. |
| Find the file | Chooses the file again when it has been moved. |
| Advanced > Freeze the picture | Keeps one picture still for two seconds, or for as long as you drag it. |
| Advanced > Take the sound to its own row | Lets you cut and move the sound apart from the picture. |
| Advanced > Edit the sound in ClipMacro | Opens the sound of a piece in ClipMacro. Saving there brings it to the video. It is in the right-click menu too. |
| Advanced > Edit the image in ImageMacro | The same for an image on the timeline. |
| Advanced > Open this picture in ImageMacro | Takes the picture at the line to ImageMacro. |
| Edit > Settings and shortcuts | Changes the shortcut of every menu line. They are on the home page in **Settings > Shortcuts > VideoMacro** too. |

## How they work

- **With no video open**, big buttons add files, open a project or begin a new one, and the projects that you had open before are below them as small pictures.
- **The timeline** has one main row, where videos and images come one after another without gaps. Layers such as texts and small pictures are above it, and music and other sounds below it. A higher layer is in front.
- **Texts and sounds follow** the piece that they are over when something before them is cut or moved. What begins at the very start, such as music, stays there. Choose nothing on the timeline to find the setting that turns this off.
- **Moved ends stick** to the ends of other pieces and to the line. Hold Alt while you drag to move freely.
- **The first video** decides the size and the frames per second of a new project. Change them with **Change the shape**.
- **The original files never change.** A project only remembers where they are, so keep them in their places. Files in the same folder as the project are found also when the whole folder moves.
- **Unsaved projects** are kept in DeviceMacro's own folder while you edit. If the computer stops, VideoMacro offers them the next time it opens.
- **The preview** is at most 1280 pixels wide, so that it goes smoothly. The finished video has its full size.
- **Export** uses the video functions of Windows and makes H.264 video with AAC sound. The longest side is at most 4096 pixels. **Use the graphics card** is often faster, and if the card can't do it, the processor makes the video.
- **Which videos open** depends on Windows. MP4, MOV, MKV, AVI and WMV with the usual kinds of video work. For videos in HEVC (H.265), which some phones and cameras make, Windows may need the HEVC extension of the Microsoft Store.

- **Samples:** each transition and each look of a text has a small picture that moves when the mouse is on it.
- **Movement and zoom:** choose **Zoom in** or another ready one, or move the picture yourself at **Start** and at **End**. Videos, images, colors and texts can move.
- **Green background:** VideoMacro finds the color at the edges of the picture, or you click it. **How much** tells how different colors go too, and **Soft edge** makes the edge softer. Put the piece on a layer, and what is under it shows through.
- **A file with a limit** gets the biggest picture that still looks good. If the first try becomes too big, it is made again a little smaller.
- **Sounds and images from a project** are edited as copies, in a folder beside the project, or in `DeviceMacro videos` before the project is saved. Your original files do not change, and **Undo** brings the old one back in the video.

## Recording the screen

- **Add > Record the screen**, or the **Record** button, asks what is recorded: a screen, all screens, one window or an area that you draw. The recording follows the window when it moves, and what is on top of the window shows too.
- It can have **the sound of the computer**, **the microphone** or both, and 15, 30 or 60 pictures in a second.
- A small bar with **Pause** and **Stop** is in the corner of the screen. Windows 10 version 2004 and newer leave it out of the video.
- The videos go to `DeviceMacro videos` in your Videos folder, unless you choose another one.
- **From a button:** the menu of every button has the recording under **VideoMacro**. **From a macro:** the step is **Screen > Record the screen**.
- The recording ends by itself when the disk is almost full. If DeviceMacro or the computer stops in the middle, that video can't be opened.

## Captions

- They use the speech model of VoiceMacro on this computer. If it is not there yet, it is downloaded once from GitHub (490 MB). The speech is not sent anywhere.
- Finnish, English and other European languages are heard. Music and noise behind the speech make mistakes more likely, so read the texts through in **Edit > All captions**.
- Each caption is an ordinary text on the timeline. **Same look for all captions**, beside the text, gives its look and place to the others.
- Made again, the captions replace the earlier ones at the same place.

## Keys

| Key | What it does |
| --- | --- |
| Space | Play or pause |
| Left, Right | One frame back or forward, and with Shift one second |
| Up, Down | To the cut before or after |
| Home, End | To the beginning or the end |
| S, Shift+S | Split, Split everything |
| Q, W | Cut away the beginning or the end of the piece |
| T | Text |
| M | Mute or unmute |
| Ctrl+I, Ctrl+E | Add files, Export video |
| Ctrl + mouse wheel | Zoom the timeline |
| Mouse wheel, Shift + mouse wheel | Move the timeline sideways, or up and down |
