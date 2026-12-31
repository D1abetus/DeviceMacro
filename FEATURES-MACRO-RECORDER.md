# Macro Recorder features

Every function and every step of the **Macro Recorder** in [DeviceMacro](README.md), and what each does.

Other lists: [DeviceMacro](FEATURES-DEVICEMACRO.md) · [ClipMacro](FEATURES-CLIPMACRO.md) · [SoundMacro](README.md#soundmacro) · [VoiceMacro](README.md#voicemacro) · [Supported devices](SUPPORTED-DEVICES.md)

**On this page**

- [The recorder](#the-recorder) · [Steps of macros](#steps-of-macros) · [A macro as a program](#a-macro-as-a-program)
- **Steps:** [Mouse](#mouse) · [Keyboard](#keyboard) · [Game controller](#game-controller) · [Wait](#wait) · [Files](#files) · [Windows](#windows) · [Computer](#computer) · [Office](#office) · [Clipboard](#clipboard) · [Text](#text) · [Variables](#variables) · [Pixel color](#pixel-color) · [Image](#image) · [Web](#web) · [Sounds and media](#sounds-and-media) · [ClipMacro steps](#clipmacro-steps) · [Launchpad and Stream Deck steps](#launchpad-and-stream-deck-steps) · [Headset](#headset) · [OBS](#obs) · [Discord](#discord) · [IF and ELSE](#if-and-else) · [Repeat](#repeat) · [Labels](#labels) · [Other](#other)

## The recorder

| Function | What it does |
| --- | --- |
| Record (F9) | Records what you do with the keyboard and mouse until you press it again. |
| Play (F10) | Plays the open macro, and stops it. |
| Folders | Keep the macros in order. They can be sorted by date or name. |
| Right-click menu | Renames, duplicates, deletes, moves or exports a macro, or makes a program of it. |
| Add shortcut | Gives the macro keys that play it in any program. |
| Edit buttons | Copy, paste, cut, delete, edit, undo, redo and select all for the steps. |
| Run time | Tells how long one round of the macro takes. |
| Settings > Playback | Repeats, speed, blocking the keyboard and mouse, pausing when you move the mouse, keeping the window in sight and the Mouse Path Overlay. |
| Mouse Path Overlay | Draws the mouse movements of the macro on the screen. |
| Stop bar | Shows at the top of the screen which macro is running, and stops it. |
| Export and Import | Save macros to a file and bring them in again, for example to share them. See [Backup](FEATURES-DEVICEMACRO.md#backup). |
| [Compile macro to exe](#a-macro-as-a-program) | Makes a program that plays the macro, also on a computer without DeviceMacro. |

### How it works

- Every macro is in a folder: **General**, one for each device, one for words, one for sounds, or your own. A macro made from a device's button goes to that device's folder.
- **Right-click a macro** in a folder for a menu: Edit, Rename, Duplicate, Delete, Move to (with the folders beside it), Select all, Export and [Compile macro to exe](#a-macro-as-a-program). On a checked macro the menu is for all the checked ones. A duplicate has no shortcut, because one shortcut can play only one macro.
- Open a macro and press **Record**, or F9. The window steps aside, and everything you do is recorded until you press F9 again. **Play**, or F10, plays it, and stops it. While the macro runs or a sound that it started plays, Play is **Stop**, also when a shortcut or a device's button started it. After a click on Play the window stays in sight and the keys go to the program behind it. A macro that uses the mouse or looks at the screen needs the window out of the way, and then only the Stop button stays. To keep the window in sight then too, turn on **Keep the window in sight while playing** in **Settings > Playback**.
- While a macro runs or its sound plays, a small bar at the top of the screen shows what started it and its name, such as **SoundMacro Sound fish1: fish** or **DeviceMacro M705 thumb button: A**, which round is going on, such as **Round 3 / 10**, and a **Stop** button. Macros that end within 3 seconds do not bring it up. It leaves the keyboard to the program in front, moves to a corner when the macro uses the middle of the top edge, and can be dragged. A game that uses exclusive full screen covers it.
  The keys work while a macro is open, also inside another program.
- Double-click a step to change it and drag over many to select them. Drag the selected ones to move them. The buttons beside **Save** copy, paste, cut, delete, edit, undo, redo and select all, and Ctrl+C, Ctrl+V, Ctrl+X, Delete, Enter, Ctrl+Z, Ctrl+Y and Ctrl+A do the same. Copied steps can be pasted into another macro. With many steps selected, **Edit** gives all their waits the same time.
- The arrow after the line number closes an IF or REPEAT to one line and opens it again. A closed block is selected, moved, copied and deleted as a whole. On **Move the mouse as recorded** the arrow shows every movement of the recording, with its spot on the screen and its time.
- **Run time**, at the bottom, is how long one round of the macro takes at its own speed, and **Random** in brackets the longest that it can take with its random times. Steps that wait for something, such as a window, are not counted, and then it says **at least**.
- **Settings**, when a macro is open, has the playback (repeats, speed, blocking the keyboard and mouse, pausing when you move the mouse, keeping the window in sight, the Mouse Path Overlay), what is recorded, and the shortcuts. Before the keyboard or mouse is blocked, a window warns about it, lets you change the shortcut that stops the macro, and asks you to test it. The playback settings are for **Play** here; how a device's button plays the macro is chosen for that button, above its macro folders: once, repeat while held, start and stop, or keep the keys down.
- **Keep the window in sight while playing**, in **Settings > Playback**, is off until you turn it on. The window then stays also when you play a macro that uses the mouse or looks at the screen, with Play or its shortcut. The clicks go through the window to the program behind it, and the steps that look at the screen see what is behind it. That goes for your own clicks too, so stop the macro with the Stop button at Play or with the shortcut. Screenshots, screen recordings and shared screens leave the window out while such a macro plays. Leaving it out needs Windows 10 version 2004 or newer.
- **Mouse Path Overlay**, in **Settings > Playback**, draws the macro's mouse movements on the screen while **Play** plays it, with a ring where it clicks. All the movements to come are there in blue from the start, and turn orange as the macro makes them. Both sides of an IF are drawn, and random movements as an area that the mouse stays in. The more random they are, the larger the area. Places that are found on the screen or in a window that the macro opens first are not known before, so they only come up in orange. **Mouse Path Overlay All**, at the top of an open macro, shows all of its movements on the screen in blue without playing it, until you press it again. It follows the changes that you make to the macro. It is off until you turn it on. The path stays for 2 seconds after the macro has ended, and each round draws a new one. Clicks go through it, and steps that look at the screen do not see it. Screenshots, screen recordings and shared screens leave it out too, and a game that uses exclusive full screen covers it. It needs Windows 10 version 2004 or newer.
- Changes are saved by themselves. **Save**, beside the macro's name, or Ctrl+S saves at once and tells that it is done.
- **Add shortcut**, on the right of each macro in the list, gives the macro keys that play it in any program: once per press, or until you press them again. No macro has a shortcut until you add one.
- A recording holds everything you type, passwords too, as plain text on this computer.

## Steps of macros

The pictures on the left of the Macro Recorder add these steps. They are here in the same order.

An **IF** step plays the steps between it and END IF only when something is so. With **IF True** that is when it is so, and with **IF False** when it is not.

### Mouse

| Step | What it does |
| --- | --- |
| Mouse click | Clicks, double-clicks, presses down, releases or holds a mouse button. It can move the mouse to a spot first. |
| Move mouse | Moves the mouse to a spot, counted from the corner of the screen or of the active window. The spot and the way there can be random. |
| Mouse wheel | Turns the wheel up, down, left or right. |
| Change DPI | Changes the speed of a supported mouse. |

### Keyboard

| Step | What it does |
| --- | --- |
| Press key | Presses, holds or releases a key, also together with Ctrl, Shift, Alt or Win. |
| Shortcut | Presses many keys together. |

### Game controller

| Step | What it does |
| --- | --- |
| Press a controller button | Presses, holds or releases a button of a controller that games see. |
| Move a stick | Moves the left or right stick in a direction, as far and as long as you choose. |
| Steam Controller's mouse and keyboard | Turns them on or off. |

The first two need a driver. See [Game controllers](FEATURES-DEVICEMACRO.md#game-controllers).

### Wait

| Step | What it does |
| --- | --- |
| Wait | Waits for a time. A random time can be added. |
| Wait for a window | Waits until a window appears or is gone. |
| Wait for your input | Waits until you press any key or mouse button, or the one that you choose. |
| Wait for a program | Waits until a program is running or has closed. |

The last three can have a time limit, and you choose what happens when it runs out: the macro stops, goes on or goes to a label.

### Files

| Step | What it does |
| --- | --- |
| Open a file or program | Opens it, also with parameters or as administrator. |
| Run PowerShell command | Runs one or many lines in Windows PowerShell without a window. |
| Copy, move or delete a file | Copies or moves a file to a folder, or puts it in the Recycle Bin. A file with the same name in the folder is replaced. |
| IF file exists | Plays the steps inside if a file or folder exists. |

- **Files > Run PowerShell command** runs a command, or many lines of them, in Windows PowerShell without a window. **Run as administrator** is off until you turn it on, and then Windows asks for permission every time. With **Wait until it is done** the next step waits for the command, and you choose whether the macro stops, goes on or goes to a label if it fails. Stopping the macro also ends the command and the programs it has started, but not a command that runs as administrator. A button does not repeat a macro that has one of those.

### Windows

| Step | What it does |
| --- | --- |
| Activate or close a window | Brings a window to the front, or closes it. |
| Move or resize a window | Puts a window in its place, in the size that you choose. |
| IF window is open or active | Plays the steps inside if a window is open, or if it is the one in front. |

- **Windows > Move or resize a window** puts a program's window in its place. Set the window where you want it once, press **Capture** or F2, and the macro takes it there every time.

### Computer

| Step | What it does |
| --- | --- |
| Shut down, Restart | Begin after 10 seconds. |
| Sleep, Lock, Log out | Happen at once. |
| Virtual desktop | Changes, makes or closes a virtual desktop of Windows, or opens Task View. |
| Print a file | Prints a PDF, a picture, a text file or another document. |

- **Computer** has **Shut down**, **Restart**, **Sleep**, **Lock**, **Log out**, **Virtual desktop** and **Print a file**. Shutting down and restarting begin after 10 seconds, the others at once, and open programs can still ask about unsaved work. **Virtual desktop** goes to the next or previous desktop of Windows or to one by its number, makes a new one, closes the open one or opens Task View. **Print a file** goes to the printer that you choose in its settings, or to the default printer of Windows. DeviceMacro itself prints PDF files, pictures (PNG, JPG, BMP, GIF, WebP) and text files, one picture to a page. Other files, such as Word documents, are printed by the program that they belong to, if it can do it. A button does not repeat a macro that prints.

### Office

| Step | What it does |
| --- | --- |
| Excel, Word, PowerPoint, Teams | Presses the shortcut of what you choose from the list of that program, such as Bold or New slide. |

- **Office** has a page for **Excel**, **Word**, **PowerPoint** and **Teams** with what their shortcuts do, such as Bold, New slide or Microphone on or off. Search or scroll, choose one, and it goes to the macro. The program comes to the front first, and the macro stops there if it is not open; without **Bring to the front first** the keys go to the window that is in front. The keys are those of the English Office. If yours uses others, change them in the same window.

### Clipboard

| Step | What it does |
| --- | --- |
| Set the clipboard text | Puts a text on the clipboard. |
| Paste | Pastes what is on the clipboard. |
| Clear the clipboard | Empties it. |
| IF clipboard | Plays the steps inside if the clipboard equals or contains a text, or is empty. |

### Text

| Step | What it does |
| --- | --- |
| Type text | Types a text at the speed that you choose. It is saved as plain text, so do not put passwords there. |
| Type date or time | Types the date or time of that moment in the format that you choose. |

### Variables

| Step | What it does |
| --- | --- |
| Create a variable | Makes a place with a name for a text or a number. |
| Set a variable | Gives it a new text, or what is on the clipboard. |
| Calculate | Puts the answer of a calculation in it. |
| Save a variable to a file or the clipboard | Writes its value there. |
| Data list | Gives it the next line of a list or a text file every time. |

- **Variables** keeps texts and numbers under a name while macros play. **Create a variable** makes one, **Set a variable** gives it a text or what is on the clipboard, and **Calculate** puts the answer of a calculation in it, such as `{count} + 1`. **Save a variable** puts it on the clipboard or in a file, which can be made if it does not exist. **Data list** gives a variable the next line of a list or a text file every time, for example inside a REPEAT.
  In the texts, names, paths and web addresses of other steps, write the name in braces, such as `{count}`, or press **Insert a variable**. A name that is not a variable stays as it is. PowerShell commands are left alone, so that a text from outside never runs as a command. All macros share the variables, and the values are gone when DeviceMacro closes.

### Pixel color

| Step | What it does |
| --- | --- |
| Find a pixel color | Looks for a color on the screen and can move the mouse there. |
| Wait for pixel color | Waits until one place on the screen gets a color, or changes to another. |
| IF pixel has a color | Plays the steps inside if one place on the screen has a color. |

- **Pixel color > Wait for pixel color** waits until the pixel at a chosen place of the screen gets a color, or changes to another one. **Pick a color** takes both the color and the place under the mouse. With a time limit you can choose what happens when the time runs out.

### Image

| Step | What it does |
| --- | --- |
| Find an image | Looks for an image on the screen and can move the mouse there. |
| IF image is found | Plays the steps inside if the image is on the screen. |
| Find a text (OCR) | Reads the text on the screen, looks for yours and can move the mouse there. |
| IF text is found | Plays the steps inside if the text is on the screen. |
| Scan Barcode / QR code | Reads a code on the screen and saves what it says. |
| Take a screenshot | Saves a picture of the screen, a window or an area. |

- **Image > Find an image** and **IF image is found** look for an image that you capture from the screen or choose from a file (PNG, JPG, BMP, GIF, WebP or ICO, at most 600 x 600 pixels). The image must be the same size as on the screen. See-through parts of it match anything. The macro keeps its own copy, so the file can go. JPG changes colors a little, so it may need a bigger **Accuracy**. The red frame in the preview limits what is looked for: drag its edges or corners to resize it, its middle to move it, or outside it to draw a new one. **Whole image** brings all of it back.
- **Image > Find a text (OCR)** reads the text on the screen and finds the ones on your list. If many of them are there, the one that is highest in the list counts. Move them in the list with the arrows or by dragging. It looks at the whole screen, the active window or an area that you choose, and can move the mouse there, straight or by a random way. If the text is in many places, choose which one: the first from the top, bottom, left or right, the one nearest to the center or to the mouse, a random one, or do not move. **IF text is found** does the same as a condition. **Test** tells what was found, or what was read instead.
  The text recognition is a part of Windows, works on your computer and sends nothing anywhere. It reads the first of your Windows languages that it knows. Small, decorated or very pale text can be misread. A small area is read faster and better than the whole screen, and DeviceMacro's own windows are left out.
- **Image > Scan Barcode / QR code** reads a code from the whole screen, the active window or an area that you choose, and saves its content to the clipboard, a variable or a file. **Variable** opens the list of your variables beside it, and you can also make a new one there. With **File** you choose whether the content is added to the end or replaces what is in the file, and whether the file is made if it does not exist. The step reads QR codes, the barcodes of products (EAN and UPC), Code 128, Code 39, Data Matrix, Aztec, PDF417 and others, also when they are turned. QR codes can also be light on dark, but barcodes with stripes must be dark on light. It can move the mouse to the code, straight or by a random way. If there are many codes, choose which one to take. With a time limit you can choose what happens when no code is found in time. **Test** tells what the code says. The reading works on your computer and sends nothing anywhere, and a web address in a code is not opened. DeviceMacro's own windows are left out.
- **Image > Take a screenshot** saves a picture of the whole screen (all screens together), the active window or a chosen area as PNG, JPG, WebP or BMP. The folder is yours to choose, and is `DeviceMacro screenshots` in your Pictures when you don't. The file gets the name you write, and after it the date and time, only the time, a number, letters or something random, such as `Screenshot_1`. It never replaces another file.

### Web

| Step | What it does |
| --- | --- |
| Open a web address | Opens a page in your browser. |
| Ping server | An IF that asks a server whether it answers. |

- **Web > Ping server** asks a server, by its name or IP address, whether it answers. It adds an IF block: with **IF True** the steps inside are played when the server answers, with **IF False** when it does not, and with **ELSE** between them you have steps for both. **REPEAT IF** has it too, for example to wait until a server is back. You choose how long the answer is waited for, 4 seconds at first. The same server is pinged at most once a second. Some servers never answer a ping, although they work, so try yours with **Test**.

### Sounds and media

| Step | What it does |
| --- | --- |
| Play a sound | Plays a sound file at the volume that you choose. |
| Stop sounds | Stops the sounds that macros play. |
| Media button | Play or pause, next track, previous track, stop, mute, volume up or volume down. |
| App volume | Sets or mutes the volume of one app only. See [Buttons](FEATURES-DEVICEMACRO.md#buttons). |

### ClipMacro steps

| Step | What it does |
| --- | --- |
| Record sound | Starts recording a clip, and the next time stops and saves it. |
| Start recording sound, Stop recording sound | Do only the one. |
| Play the latest clip | Plays the newest recorded clip. |

More in [Recording clips](FEATURES-CLIPMACRO.md#recording-clips).

### Launchpad and Stream Deck steps

The two devices have menus of their own.

| Step | What it does |
| --- | --- |
| Change pad color | Launchpad: gives a pad another color and light. |
| Next page, Previous page, Go to page | Open another page of pads or keys. |
| Stealth on or off | Turns the lights and displays off while the pads and keys keep working. |

### Headset

| Step | What it does |
| --- | --- |
| Change a headset setting | Changes the noise control, the equalizer, your own voice in the headset or the volume of the microphone of an [Arctis Nova Pro Wireless](FEATURES-DEVICEMACRO.md#arctis-nova-pro-wireless). |

### OBS

| Step | What it does |
| --- | --- |
| Switch the scene | Goes to the scene that you choose. |
| Mute a sound | Mutes a sound source of OBS, or lets it be heard. |
| Show or hide a source | Shows or hides a source. |
| Stream, Recording, Virtual camera, Replay buffer | Start or stop it. |
| Pause the recording | Pauses the recording, or goes on with it. |
| Save the replay | Saves what the replay buffer has. |

See [OBS and Discord](FEATURES-DEVICEMACRO.md#obs-and-discord) for connecting it.

### Discord

| Step | What it does |
| --- | --- |
| Microphone | Mutes your microphone, or turns it on. |
| Deafen | Stops you from hearing the others, or lets you hear them again. |
| Push to talk | Changes between push to talk and voice activity. |
| Leave the call | Leaves the voice call. |

See [OBS and Discord](FEATURES-DEVICEMACRO.md#obs-and-discord) for connecting it.

### IF and ELSE

| Step | What it does |
| --- | --- |
| IF ... | The IF steps of the other menus, all in one place. |
| ELSE | Begins the steps that are played when the IF is not so. |
| END IF | Ends the IF. |

### Repeat

| Step | What it does |
| --- | --- |
| REPEAT | Plays the steps up to END REPEAT as many times as you choose, or until stopped. |
| REPEAT IF | Repeats them only as long as a condition is so. |
| END REPEAT | Ends the steps that are repeated. |
| Leave the REPEAT | Goes on from END REPEAT at once. |

- **Repeat > REPEAT IF** repeats the steps up to END REPEAT only as long as a condition is so. Give the most rounds at the top (0 is no limit), choose one of the IFs from the menu, and its settings come below it. **Check the IF** says when: **On every repeat** ends the repeating when the condition is not so any more, and **Only the first time** plays all the rounds or none.

### Labels

| Step | What it does |
| --- | --- |
| Label | Marks a place in the macro. |
| Go to label | Goes on from that place. |

- **Labels > Label** marks a place in the macro, and **Go to label** jumps there, up or down. Steps that have a time limit can also go to a label when the time runs out: choose **go to label** and then the label. When a label gets a new name, the steps that go to it follow.

### Other

| Step | What it does |
| --- | --- |
| Run another macro | Plays another macro, and goes on when it has ended. |
| Stop this macro | Ends the macro. |
| Show a message | Shows a text in a window, and goes on when you close it. |
| Comment | A note for yourself. It does nothing. |

## A macro as a program

Right-click a macro in the Macro Recorder and choose **Compile macro to exe**. It makes one exe file that plays the macro when you open it and then closes itself. It works on other Windows computers too, also without DeviceMacro.

- It plays the way **Play** does with the **Playback** settings at that moment: repeats, speed, blocking the keyboard and mouse, and so on. The shortcut of Play, normally F10, stops it, and so does **Stop** on the bar that comes up after 3 seconds. If it can't go on, it tells why.
- The macros that it runs and the sounds that it plays come along. Other files and programs that its steps use must be on the computer. Sounds play on the output that Windows uses.
- The keys go to the window in front, which is usually the folder where you opened the file. Begin the macro with **Activate or close a window** or **Open a file or program** if it types something.
- Steps that need a device or a connection of DeviceMacro can't be in it: mouse DPI, Launchpad, Stream Deck, headset, the Steam Controller's mouse and keyboard, OBS, Discord, and recording sound or playing the latest clip. DeviceMacro tells which ones they are.
- The file is about 32 MB, because all of DeviceMacro is in it. It does not follow later changes of the macro: compile it again.
- It is not signed, so Windows may warn on another computer: choose **More info**, then **Run anyway**. Some antivirus programs may stop it.
- Anyone who has the file can find out what the macro does and types, so do not share one that has a password in it.
