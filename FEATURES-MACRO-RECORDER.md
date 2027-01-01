# Macro Recorder features

Every function and every step of the **Macro Recorder** in [DeviceMacro](README.md), and what each does.

Other lists: [DeviceMacro](FEATURES-DEVICEMACRO.md) · [ClipMacro](FEATURES-CLIPMACRO.md) · [SoundMacro](README.md#soundmacro) · [VoiceMacro](README.md#voicemacro) · [Supported devices](SUPPORTED-DEVICES.md)

**On this page**

- [The recorder](#the-recorder) · [Steps of macros](#steps-of-macros) · [A macro as a program](#a-macro-as-a-program)
- **Steps:** [Mouse](#mouse) · [Keyboard](#keyboard) · [Game controller](#game-controller) · [Wait](#wait) · [User input](#user-input) · [Files](#files) · [Windows](#windows) · [Computer](#computer) · [Office](#office) · [Clipboard](#clipboard) · [Text](#text) · [Pixel color](#pixel-color) · [Image](#image) · [Web](#web) · [Audio](#audio) · [ClipMacro steps](#clipmacro-steps) · [Device](#device) · [Launchpad and Stream Deck steps](#launchpad-and-stream-deck-steps) · [Headset](#headset) · [OBS](#obs) · [Discord](#discord) · [Variables](#variables) · [IF and ELSE](#if-and-else) · [Repeat](#repeat) · [Labels](#labels) · [Other](#other)

## The recorder

| Function | What it does |
| --- | --- |
| Record (F9) | Records what you do with the keyboard and mouse until you stop it. |
| Play and Stop (F10) | Play the open macro, and stop it. |
| Pause and Resume | Make the macro or the recording stand still, and go on from the same place. |
| Debug | Plays the macro one step at a time (F11) and shows the values of the variables. |
| Settings > Shortcuts | Has the keys for recording, playing, pausing and stopping, and tells when a key is already used for something. |
| Folders | Keep the macros in order. They can be sorted by date or name. |
| Right-click menu | Renames, duplicates, deletes, moves or exports a macro, or makes a program of it. |
| Add shortcut | Gives the macro keys that play it in any program. |
| Edit buttons | Copy, paste, cut, delete, edit, undo, redo and select all for the steps. |
| Search (Ctrl+F) | Finds a step from all the menus by its name or another word for it, and adds it to the macro. |
| Run time | Tells how long one round of the macro takes. |
| Settings > Playback | Repeats, speed, blocking the keyboard and mouse, pausing when you move the mouse, keeping the window in sight and the Mouse Path Overlay. |
| Mouse Path Overlay | Draws the mouse movements of the macro on the screen. |
| Bar at the top of the screen | Shows which macro is running and which round is going on. Pauses and stops the macro or the recording. |
| Export and Import | Save macros to a file and bring them in again, for example to share them. See [Backup](FEATURES-DEVICEMACRO.md#backup). |
| [Compile macro to exe](#a-macro-as-a-program) | Makes a program that plays the macro, also on a computer without DeviceMacro. |

### How it works

- Every macro is in a folder: **General**, one for each device, one for words, one for sounds, or your own. A macro made from a device's button goes to that device's folder.
- **Right-click a macro** in a folder for a menu: Edit, Rename, Duplicate, Delete, Move to (with the folders beside it), Select all, Export and [Compile macro to exe](#a-macro-as-a-program). On a checked macro the menu is for all the checked ones. A duplicate has no shortcut, because one shortcut can play only one macro.
- Open a macro and press **Record**, or F9. The window steps aside, and everything you do is recorded until you press F9 again. **Play**, or F10, plays it, and **Stop**, or F10, stops it. While the macro or a sound that it started plays, Play is **Pause**, and then **Resume**. Each button shows the shortcut that does the same. After a click on Play the window stays in sight and the keys go to the program behind it. A macro that uses the mouse or looks at the screen needs the window out of the way, and then Pause and Stop are on the small bar at the top of the screen. For a macro that is not known to be long, the bar comes after 3 seconds. To keep the window in sight then too, turn on **Keep the window in sight while playing** in **Settings > Playback**.
- **Pause** makes the macro stand still, also in the middle of a wait, and **Resume** goes on from there. Meanwhile its sounds are quiet, the keys it holds are up, and nothing is blocked. A step that has begun to open or run something finishes it first. When you pause a recording, what you do is left out until you resume it.
- **Debug** plays the macro one step at a time, once. A window shows the step that was done, the one that comes next, and the values of all variables, with those that the last step changed in orange. **Step**, or F11, does the next step, **Resume** plays on without stopping until you press **Pause**, and **Stop** ends it. The next step is also marked in the list. A macro that another one runs is gone through step by step too. If the macro can't go on, the window tells which step failed and why, and the last values stay until you close it.
- While a macro waits for the next step, the keys it holds are up and its sounds play on. The keyboard and mouse are never blocked in Debug. If the macro uses the mouse, use F11, so that the mouse stays where the macro left it. F11 belongs to other programs when nothing is being debugged, and you can change it in **Settings > Shortcuts** (**Debug: next step**).
- The buttons and shortcuts are for what was started in the Macro Recorder. The same macro goes on when a device's button, its own shortcut, SoundMacro or VoiceMacro has started it. **Stop all macros** stops everything.
- **Settings > Shortcuts** has **Record / Pause**, **Record / Stop** (F9), **Play / Pause**, **Play / Stop** (F10), **Record**, **Play**, **Stop**, **Pause**, **Debug: next step** (F11) and **Stop all macros**. Those without a key here are empty until you set them. They work while a macro is open, also inside another program. If a shortcut is already used for something, a window tells where: **Cancel** changes nothing, **Swap** gives your old shortcut to the other one, and **Unbind** leaves the other one without.
- While you record, a small bar at the top of the screen has **Pause** and **Stop**. A similar bar comes up while a macro runs or its sound plays. It shows what started it and its name, such as **SoundMacro Sound fish1: fish** or **DeviceMacro M705 thumb button: A**, and which round is going on: **Round 1/30**, or only **Round 1** when it goes on until stopped. A macro played in the Macro Recorder brings it up at once when it is known to last 3 seconds or more, and others after 3 seconds, so short ones do not make it flash. The bar leaves the keyboard to the program in front, moves to a corner when the macro uses the middle of the top edge, and can be dragged. A game that uses exclusive full screen covers it.
- Double-click a step to change it and drag over many to select them. Drag the selected ones to move them. The buttons beside **Save** copy, paste, cut, delete, edit, undo, redo and select all, and Ctrl+C, Ctrl+V, Ctrl+X, Delete, Enter, Ctrl+Z, Ctrl+Y and Ctrl+A do the same. Copied steps can be pasted into another macro. With many steps selected, **Edit** gives all their waits the same time.
- The arrow after the line number closes an IF or REPEAT to one line and opens it again. A closed block is selected, moved, copied and deleted as a whole. On **Move the mouse as recorded** the arrow shows every movement of the recording, with its spot on the screen and its time.
- **Run time**, at the bottom, is how long one round of the macro takes at its own speed, and **Random** in brackets the longest that it can take with its random times. Steps that wait for something, such as a window, are not counted, and then it says **at least**.
- **Settings**, when a macro is open, has the playback (repeats, speed, blocking the keyboard and mouse, pausing when you move the mouse, keeping the window in sight, the Mouse Path Overlay), what is recorded, and the shortcuts. Before the keyboard or mouse is blocked, a window warns about it, lets you change the shortcut that stops the macro, and asks you to test it. The playback settings are for **Play** here; how a device's button plays the macro is chosen for that button, above its macro folders: once, repeat while held, start and stop, or keep the keys down.
- **Keep the window in sight while playing**, in **Settings > Playback**, is off until you turn it on. The window then stays also when you play a macro that uses the mouse or looks at the screen, with Play or its shortcut. The clicks go through the window to the program behind it, and the steps that look at the screen see what is behind it. That goes for your own clicks too, so stop the macro with Stop on the bar at the top of the screen or with the shortcut. Screenshots, screen recordings and shared screens leave the window out while such a macro plays. Leaving it out needs Windows 10 version 2004 or newer.
- **Mouse Path Overlay**, in **Settings > Playback**, draws the macro's mouse movements on the screen while **Play** plays it, with a ring where it clicks. All the movements to come are there in blue from the start, and turn orange as the macro makes them. Both sides of an IF are drawn, and random movements as an area that the mouse stays in. The more random they are, the larger the area. Places that are found on the screen or in a window that the macro opens first are not known before, so they only come up in orange. **Mouse Path Overlay All**, at the top of an open macro, shows all of its movements on the screen in blue without playing it, until you press it again. It follows the changes that you make to the macro. It is off until you turn it on. The path stays for 2 seconds after the macro has ended, and each round draws a new one. Clicks go through it, and steps that look at the screen do not see it. Screenshots, screen recordings and shared screens leave it out too, and a game that uses exclusive full screen covers it. It needs Windows 10 version 2004 or newer.
- Changes are saved by themselves. **Save**, beside the macro's name, or Ctrl+S saves at once and tells that it is done.
- **Add shortcut**, on the right of each macro in the list, gives the macro keys that play it in any program: once per press, or until you press them again. No macro has a shortcut until you add one.
- A recording holds everything you type, passwords too, as plain text on this computer.

## Steps of macros

The pictures on the left of the Macro Recorder add these steps. They are here in the same order.

**Search**, the magnifying glass above the pictures, or Ctrl+F, finds a step from all the menus. Write a part of its name, its menu or another word for it, such as **loop** for REPEAT. Beside each step is the menu it is in. Click a step to add it, or choose it with the arrow keys and press Enter.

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
| Wait for user voice command | Waits until you say one of the words on your list. It is also in [User input](#user-input), which tells more. |
| Wait for sound | Waits until one of the sounds on your list is heard. It is also in [Audio](#audio), which tells more. |
| Wait for a program | Waits until a program is running or has closed. |
| Wait for pixel color | Waits until one place on the screen gets a color, or changes to another. It is also in [Pixel color](#pixel-color), which tells more. |
| Wait for an image | Waits until an image appears on the screen, or until it is gone. It is also in [Image](#image), which tells more. |
| Wait for an object | Waits until a thing such as a person, an animal or a car appears on the screen, or until it is gone. It is also in [Image](#image), which tells more. |
| Wait for a change on the screen | Waits until something changes in an area of the screen, in the active window or on the whole screen. |
| Wait for a change on the clipboard | Waits until something is copied. |
| Wait for a file | Waits until a file or folder changes, exists or is gone. |
| Wait for a clock time | Waits until the clock shows a time, such as 08:30. |

All but the first and the last can have a time limit, and you choose what happens when it runs out: the macro stops, goes on or goes to a label.

- **Changes** are counted from when the macro comes to the step. If the step before it presses keys, clicks or opens something, they are counted from before that one, so Ctrl + C followed by **Wait for a change on the clipboard** works however fast the program copies.
- **Wait > Wait for a change on the screen** has a **Threshold Level** for how much a color may differ, and a smallest part of the area, in percent, that must change. Choose a small area, because clocks and animations are changes too. The windows of DeviceMacro and what happens while the macro is paused do not count.
- **Wait > Wait for a change on the clipboard** goes on for anything that is copied: texts, pictures, files, and also the same text again. What you copy while the macro is paused does not count.
- **Wait > Wait for a file** can also wait until no program writes to the file any more, such as for a big file that is still being copied. A folder changes when a file right in it does.
- **Wait > Wait for a clock time** takes times like 08:30, 08:30:15 and 8:30 PM, and the time can come from a variable. If the time has passed today, the macro waits until tomorrow or goes on at once, as you choose. The speed of the macro does not change it. The computer must be awake.

### User input

| Step | What it does |
| --- | --- |
| Wait for user input | Waits until you press any key or mouse button, or the one that you choose. |
| Wait for user voice command | Waits until you say one of the words on your list. |
| Ask for a text | Shows a question with a text field, and saves your answer to a variable. |
| Choose from a list | Shows a list of your lines, and saves the one that you choose to a variable. |
| Choose a file or folder | Lets you choose a file or a folder, and saves its path to a variable. |
| Choose a date or time | Shows a calendar, a clock time or both, and saves your choice to a variable. |
| Choose a color | Shows a color picker, and saves the color to a variable. |
| Dictate a text | Writes down what you say, and saves the text to a variable. |
| Speak to file | Writes down what you say to a text file, a Word file or an Excel file. |
| Ask Yes or No | An IF that shows a question with the buttons Yes and No, and plays the steps by your answer. |
| Voice command Yes or No | An IF that asks in a window or aloud, listens to your answer and plays the steps by it. |

All of them can have a time limit, and you choose what happens when it runs out.

- **User input > Wait for user voice command** listens to the microphone that you choose until you say one of your words. A word can also be a short phrase, and forms that mean the same go together with a comma, such as `stop, halt`. What you said goes to the variable `command`, or another one that you choose, as the first form of that word, so **IF variable** can do different things for different words. When the time limit runs out, the macro stops, goes on or goes to a label.
- **User input > Ask for a text** stops the macro at a question until you write an answer and press OK. The answer goes to the variable `answer`, or another one that you choose, and the next steps can use it as `{answer}`, for example to type it, to open a web address with it or to compare it with **IF variable**. You can give an answer that is in the field at first. If you press Cancel or the time limit runs out, the macro stops, goes on or goes to a label, as you choose.
- **The four Choose steps** wait, like **Ask for a text**, until you choose and press OK. The choice goes to the variable `choice`, `file`, `date` or `color`, or another one that you choose. If you press Cancel or the time limit runs out, the macro stops, goes on or goes to a label, as you choose.
  - **Choose from a list:** a line can have a variable in it, and a variable with many lines brings all of them to the list. The arrow keys and Enter, or a double click, choose a line.
  - **Choose a file or folder:** you can allow only some file types, such as png and jpg, and say which folder is open at first. You can also write or paste the path.
  - **Choose a date or time:** the format, such as `2027-01-31` or `31.1.2027 14:30`, tells what is asked and how it is saved.
  - **Choose a color:** the color is saved as `#RRGGBB`, such as `#FF0000` for red.
- **User input > Dictate a text** listens to the microphone that you choose and turns your speech into text, in English or Finnish. It ends when you have been silent for 2 seconds, or as long as you choose. The text goes to the variable `dictation`, or another one that you choose, and the next steps can use it as `{dictation}`, for example to type it or to search the web with it. The text has capital letters and punctuation, and **Small letters without punctuation** leaves them out, which suits searches and **IF variable**. The bar at the top of the screen says **Speak now** when the microphone is open. The time limit is for beginning to speak: if you say nothing in time, the macro stops, goes on or goes to a label, and the variable stays as it was.
- **User input > Speak to file** is like **Dictate a text**, but it writes what you say to a file. The end of the file's name tells what it is: `.docx` is a Word file, `.xlsx` an Excel file, and others, such as `.txt`, are text files. Each time the step is played, the text goes to the end of the file: on a new line, as a new paragraph in Word, or as a new row in the first column of the first sheet in Excel. What else is in the file stays as it was. You can also replace what is in the file, and save the text to a variable too. Word and Excel don't have to be installed, but the file must not be open in them meanwhile. If the file can't be written to, the macro stops before it listens.
- **User input > Ask Yes or No** adds an IF block: with **IF True** the steps inside are played when you answer Yes, with **IF False** when you answer No, and with **ELSE** between them you have steps for both. It is also in the IF menu, and in **REPEAT IF** and **REPEAT UNTIL**, for example to ask after every round whether to go on. Closing the question is a No. When a time limit runs out, the answer is No, the macro stops or it goes to a label, as you choose.
- **User input > Voice command Yes or No** is the same kind of IF block, but you say the answer. The question comes in a window, which also has the buttons Yes and No, or is read aloud with a voice of Windows. In English yes, yeah, yep, sure and okay are a Yes, and no, nope, nah and no thanks a No. In Finnish they are kyllä, joo, juu and jep, and ei, en and ei kiitos. An answer that has both is a No. When the time limit runs out, the answer is No, the macro stops or it goes to a label.
- **Threshold Level**, in both voice steps, sets how exact the match must be, in the same way as in VoiceMacro. Make it higher if the step reacts to other words, and lower if it does not hear yours. When none of your words is heard, **Test** in **Wait for user voice command** tells which one was nearest and how well it matched. **Also react when a word is part of a longer sentence** is on at first. Then a word counts in a sentence whatever the level is. Turn it off if the word must be said on its own.
- **Dictate a text**, **Speak to file** and the two voice steps recognize speech on your computer and send it nowhere, in the same way as [VoiceMacro](README.md#voicemacro). The first use downloads the speech model (490 MB) from GitHub, unless VoiceMacro has it already, so press **Test** in the step once before you need it. The microphone is open only while the step listens, and the time limit begins when it starts to listen. What you say while the macro is paused does not count.
- After the answer, the keyboard goes back to the program that had it before the question. The keyboard and mouse are not blocked while a question waits.

### Files

| Step | What it does |
| --- | --- |
| Open a file or program | Opens it, also with parameters or as administrator. |
| Copy, move or delete a file | Copies or moves a file to a folder, or puts it in the Recycle Bin. A file with the same name in the folder is replaced. |
| IF file exists | Plays the steps inside if a file or folder exists. |

### Windows

| Step | What it does |
| --- | --- |
| Activate or close a window | Brings a window to the front, or closes it. |
| Move or resize a window | Puts a window in its place, in the size that you choose. |
| Minimize or maximize a window | Minimizes or maximizes a window, or restores it. |
| Keep a window always on top | Keeps a window on top of all the others, or stops that. |
| Make a window see-through | Makes a window see-through, as much as you choose, or solid again. |
| IF window is open or active | Plays the steps inside if a window is open, or if it is the one in front. |

- **Windows > Move or resize a window** puts a program's window in its place. Set the window where you want it once, press **Capture** or F2, and the macro takes it there every time.
- **Windows > Keep a window always on top** and **Make a window see-through** change to the other way each time by default, so one button turns them on and off. You can also choose one way. See-through goes from 1 to 90 percent. Both stay until a macro changes them back or the window is closed, also when DeviceMacro closes.
- The steps that minimize, maximize, keep on top and make see-through use the window in front when you choose no program and title. They can't change the window of a program that runs as administrator, unless DeviceMacro does too. A few programs take care of their own see-through, and then the macro stops there and tells it.

### Computer

| Step | What it does |
| --- | --- |
| Shut down, Restart | Begin after 10 seconds. |
| Sleep, Lock, Log out | Happen at once. |
| Wake another computer | Wakes a computer of your network with Wake-on-LAN. |
| Virtual desktop | Changes, makes or closes a virtual desktop of Windows, or opens Task View. |
| Set wallpaper | Changes the background picture of the Windows desktop. |
| Print a file | Prints a PDF, a picture, a text file or another document. |
| Print page | Prints what shows in the active window on one page. |
| Run PowerShell command | Runs one or many lines in Windows PowerShell without a window. |
| IF program is running | Plays the steps inside when a program is running, also in the background without a window. |
| IF battery level | Plays them when the battery of a device or of the computer is below or above a charge that you choose. |
| IF battery is charging | Plays them when the battery of a device or of the computer is on the charger. |
| IF network is connected | Plays them when the internet, any network, Wi-Fi or a network cable is connected. |
| IF computer is idle | Plays them when the keyboard and mouse have not been used for a time. |

- **Computer** has **Shut down**, **Restart**, **Sleep**, **Lock**, **Log out**, **Wake another computer**, **Virtual desktop**, **Print a file**, **Print page** and **Run PowerShell command**. Shutting down and restarting begin after 10 seconds, the others at once, and open programs can still ask about unsaved work. **Virtual desktop** goes to the next or previous desktop of Windows or to one by its number, makes a new one, closes the open one or opens Task View. **Print a file** goes to the printer that you choose in its settings, or to the default printer of Windows. DeviceMacro itself prints PDF files, pictures (PNG, JPG, BMP, GIF, WebP) and text files, one picture to a page. Other files, such as Word documents, are printed by the program that they belong to, if it can do it. **Print page** prints what shows in the active window on one page of the chosen printer. What must be scrolled to is left out, so print a whole web page or document with the program's own printing, such as with a **Shortcut** step of Ctrl + P. A button does not repeat a macro that prints.
- **Computer > Set wallpaper** sets a picture of yours (PNG, JPG, BMP or GIF) as the background of the Windows desktop. You choose how it is placed, with the same choices as in Windows: fill, fit, stretch, tile, center or span. It goes to all screens or to one of them, counted from the left. The wallpaper stays until something changes it, so keep the picture where it is. **Set it now** tries it at once.
- **Computer > Wake another computer** sends the Wake-on-LAN message to the MAC address of a computer. Write its name or IP address while it is on, and **Find the MAC address** gets the address. Both computers must be in the same network, and the other one best with a cable. Wake-on-LAN must be on in its BIOS and in the settings of its network card in Windows. The message goes only to your own network and nobody answers it, so use **REPEAT UNTIL** with **Ping server** to wait until the computer is on.
- **Computer > Run PowerShell command** runs a command, or many lines of them, in Windows PowerShell without a window. **Run as administrator** is off until you turn it on, and then Windows asks for permission every time. With **Wait until it is done** the next step waits for the command, and you choose whether the macro stops, goes on or goes to a label if it fails. Stopping the macro also ends the command and the programs it has started, but not a command that runs as administrator. A button does not repeat a macro that has one of those.
- **IF battery level** and **IF battery is charging**, also in the Device menu, are for the wireless mice, keyboards and headsets that DeviceMacro shows a charge for, and for the computer's own battery. **Any device** means that one of the connected devices is enough, such as any of them below 20%. When the charge is not known, such as when the device is off, the condition is not so, and then **IF False** plays its steps. **Test** shows the charge now. Some devices tell it only in big steps, and the old M705 only while a button set in the app is used.
- **IF network is connected**, also in the Web menu, looks at what Windows knows and sends nothing. To test the connection itself, use **Web > Ping server**.
- **IF computer is idle** counts from the last time you pressed or moved something. What the macros of DeviceMacro press does not count, so a macro can keep looking. Game controllers, and device buttons that only start macros, do not count as use. **Test for 5 s** tells if a device moves by itself, because then the computer is never idle.
- All of them work in **REPEAT IF** and **REPEAT UNTIL** too. Put a **Wait** inside the REPEAT when it waits for something, such as a battery to be charged.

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
| Wait for a change on the clipboard | Waits until something is copied. It is also in [Wait](#wait), which tells more. |
| IF clipboard | Plays the steps inside if the clipboard equals or contains a text, or is empty. |

### Text

| Step | What it does |
| --- | --- |
| Type text | Types a text at the speed that you choose. It is saved as plain text, so do not put passwords there. |
| Type date or time | Types the date or time of that moment in the format that you choose. |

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
| Wait for an image | Waits until an image appears on the screen, or until it is gone. |
| IF image is found | Plays the steps inside if the image is on the screen. |
| Find a text (OCR) | Reads the text on the screen, looks for yours and can move the mouse there. |
| IF text is found (OCR) | Plays the steps inside if the text is on the screen. |
| Scan text (OCR) | Reads all the text in an area, which you can draw while the macro plays, and saves it. |
| Find barcode / QR code | Looks for a code on the screen, saves what it says and can move the mouse there. |
| IF barcode / QR code | Plays the steps inside if a code is on the screen, any code or one that says what you choose. |
| Scan barcode / QR code | Reads a code from an area, which you can draw while the macro plays, and saves what it says. |
| Find an object | Looks for things such as people, animals or cars on the screen and can move the mouse there. |
| Wait for an object | Waits until a thing such as a person, an animal or a car appears on the screen, or until it is gone. |
| IF object recognition | Plays the steps inside if a thing such as a person, an animal or a car is on the screen. |
| Object recognition | Tells and saves what is in an area, which you can draw while the macro plays. |
| Take a screenshot | Saves a picture of the screen, a window or an area. |

- **Image > Find an image** and **IF image is found** look for an image that you capture from the screen or choose from a file (PNG, JPG, BMP, GIF, WebP or ICO, at most 600 x 600 pixels). The image must be the same size as on the screen, unless **Find it in other sizes too** is on. See-through parts of it match anything. The macro keeps its own copy, so the file can go. JPG changes colors a little, so it may need a bigger **Threshold Level**. The red frame in the preview limits what is looked for: drag its edges or corners to resize it, its middle to move it, or outside it to draw a new one. **Whole image** brings all of it back.
- **Find it in other sizes too**, in **Find an image**, **Wait for an image** and **IF image is found**, finds the image also when it is from half to double its size on the screen. Use it if a program changes the size of its pictures, or if Windows or the program is used with another scaling or zoom than when the image was captured. An image of the same size is still looked for first. **At least % alike** tells how much an image of another size must look like the wanted one: 80 is usual, and **Test** tells how alike the found one is, or what came nearest. Programs that draw small text with sharp edges can need less, such as 70. Two images that differ only a little, such as two lines of text with other numbers, can be taken for each other, so for texts **Find a text (OCR)** is better. Looking through a whole screen takes about half a second, or longer on a large screen, so a small area helps. It can't be used with **Only the coordinate**, or for an image that is all one color.
- **Image > Wait for an image** waits until an image appears on the screen, or until it is gone. The image is chosen as in **Find an image**, and it is looked for on the whole screen, in the active window, in an area that you choose or only at its own place. When it appears, the macro can move the mouse there and save the place to variables. Without a time limit the macro waits as long as it takes; with one you choose what happens when the time runs out.
- **Image > Find a text (OCR)** reads the text on the screen and finds the ones on your list. If many of them are there, the one that is highest in the list counts. Move them in the list with the arrows or by dragging. It looks at the whole screen, the active window or an area that you choose, and can move the mouse there, straight or by a random way. If the text is in many places, choose which one: the first from the top, bottom, left or right, the one nearest to the center or to the mouse, a random one, or do not move. **IF text is found (OCR)** does the same as a condition. **Test** tells what was found, or what was read instead.
  The text recognition is a part of Windows, works on your computer and sends nothing anywhere. It reads the first of your Windows languages that it knows. Small, decorated or very pale text can be misread. A small area is read faster and better than the whole screen, and DeviceMacro's own windows are left out.
- **Image > Scan text (OCR)** reads all the text in one part of the screen and saves it to the clipboard, a variable or a file. With **User capture** you draw the area yourself while the macro plays: the screen goes darker, and you drag over the text. The time limit tells how long the macro waits for you to begin, and what it does when the time runs out: stop, go on with the next step or go to a label. Esc or a right click gives up and does the same. The other choices are the whole screen, the active window and an area that you choose beforehand. **Clean text** takes out extra spaces and stray marks such as | and •, and joins sentences and words that were cut at the end of a line. If there is no text, what was saved before stays as it is. The reading is the same as in **Find a text (OCR)**, on your computer.
- **Image > Find barcode / QR code** finds a code on the whole screen, the active window or an area that you choose, and saves its content to the clipboard, a variable or a file. **Variable** opens the list of your variables beside it, and you can also make a new one there. With **File** you choose whether the content is added to the end or replaces what is in the file, and whether the file is made if it does not exist. The step reads QR codes, the barcodes of products (EAN and UPC), Code 128, Code 39, Data Matrix, Aztec, PDF417 and others, also when they are turned. QR codes can also be light on dark, but barcodes with stripes must be dark on light. It can move the mouse to the code, straight or by a random way. If there are many codes, choose which one to take. With a time limit you can choose what happens when no code is found in time. **Test** tells what the code says. The reading works on your computer and sends nothing anywhere, and a web address in a code is not opened. DeviceMacro's own windows are left out.
- **Image > IF barcode / QR code** plays the steps inside it when a code is on the whole screen, in the active window or in an area that you choose. Any code is enough, or choose that the code must say exactly your text or contain it. If there are many codes, one that fits is enough. What the code says goes to a variable, such as `{code_text}`, and the mouse can move there. It looks once, so to wait for a code put it in **REPEAT UNTIL**.
- **Image > Scan barcode / QR code** reads a code from the area that you draw while the macro plays (**User capture**), the whole screen, the active window or an area that you choose beforehand. The time limit, giving up and saving work as in **Scan text (OCR)**, and the codes are the same as in **Find barcode / QR code**. If there are many codes, the topmost one is taken. If there is no code, what was saved before stays as it is.
- **Image > Find an object** finds things such as people, animals, cars and chairs in what is on the screen. Tick the ones you look for, or none to find any of them. It looks at the whole screen, the active window or an area that you choose, and can move the mouse there, straight or by a random way. If there are many, such as five horses in a picture, choose which one the mouse goes to: the one nearest to the center or to the mouse, the first from the top, bottom, left or right, or a random one. The place goes to variables, such as `{object_x}` and `{object_y}`, and the number of the things to one more if you want, such as `{object_count}`, which is 0 when nothing was found.
- **Image > Wait for an object**, which is in the **Wait** menu too, waits until one of the things that you ticked appears on the screen, or until none of them is there. When one appears, the macro can move the mouse there and save the place and the number, as in **Find an object**. Without a time limit the macro waits as long as it takes; with one you choose what happens when the time runs out. Looking again and again takes power from the computer, so a small area helps.
- **Image > IF object recognition** plays the steps inside it when one of the things that you ticked is on the screen, or any thing if you ticked none. The other choices are the same as in **Find an object**, without the time limit: it looks once.
- **Image > Object recognition** tells what is in one part of the screen, such as "horse: 5, person: 1", and saves it to the clipboard, a variable or a file. With **User capture** you draw the area yourself while the macro plays, as in **Scan text (OCR)**. You can save the names and numbers, only the names, or only how many there are, and a window can show the answer too.
  These steps know 80 common things, and nothing else: the buttons and icons of programs are for **Find an image** and **Find a text (OCR)**. Photos and videos work best, and drawn or small things can be missed or taken for something else. **At least % sure** sets how easily something counts, and **Test** tells what was recognized. The first use downloads the network that does this from GitHub (101 MB). After that it works without the internet, and nothing on the screen is sent anywhere. The whole screen takes longer than a small area. DeviceMacro's own windows are left out.
- **Image > Take a screenshot** saves a picture of the whole screen (all screens together), the active window or a chosen area as PNG, JPG, WebP or BMP. The folder is yours to choose, and is `DeviceMacro screenshots` in your Pictures when you don't. The file gets the name you write, and after it the date and time, only the time, a number, letters or something random, such as `Screenshot_1`. It never replaces another file.

### Web

| Step | What it does |
| --- | --- |
| Open a web address | Opens a page in your browser. |
| Ping server | An IF that asks a server whether it answers. |
| DNS check | An IF that tests whether DNS gives an IP address for a name, and saves the address. |
| IF network is connected | See [Computer](#computer). |

- **Web > Ping server** asks a server, by its name or IP address, whether it answers. It adds an IF block: with **IF True** the steps inside are played when the server answers, with **IF False** when it does not, and with **ELSE** between them you have steps for both. **REPEAT IF** has it too, for example to wait until a server is back. You choose how long the answer is waited for, 4 seconds at first. The same server is pinged at most once a second. Some servers never answer a ping, although they work, so try yours with **Test**.
- **Web > DNS check** tests whether DNS gives an IP address for a name, such as `google.com`. It is an IF block like **Ping server**: **IF True** when an address comes, **IF False** when it does not. It asks the DNS server of your network every time, so an old answer in the memory of Windows or a line in the hosts file does not count. **Test** shows the address. The step brings the variable `dns_ip` with it, and the address goes there, so the next steps can use it as `{dns_ip}`. You can change the name or leave it empty. When no address comes, the variable keeps what it had.

### Wi-Fi and Bluetooth

| Step | What it does |
| --- | --- |
| Wi-Fi on or off, Bluetooth on or off | Turns it on, off or the other way, like the button in Windows. |
| IF Wi-Fi is connected | An IF that tests whether any Wi-Fi network, or the one that you choose, is connected. |
| Connect to Wi-Fi | Connects to a network that Windows has saved. |
| IF Bluetooth is connected | An IF that tests whether any Bluetooth device, or the one that you choose, is connected. |
| Connect a Bluetooth device | Connects paired headphones, speakers and other sound devices, and waits for the others. |

- **Connect to Wi-Fi** needs no password, because it uses what Windows has saved. Connect to a new network once in Windows first. The next step begins when the network has given the computer an address.
- **Connect a Bluetooth device** works for devices that are paired with the computer. Windows lets programs connect only sound devices. Others, such as mice and controllers, connect by themselves when you turn them on, and the step waits for that.
- Both are tried again until the time limit, 30 seconds at first, runs out. Then the macro stops, goes on or goes to a label.
- **Choose** lists the saved networks and the paired devices. Turning Bluetooth off also cuts a Bluetooth mouse and keyboard.

### Audio

| Step | What it does |
| --- | --- |
| Play a sound | Plays a sound file at the volume that you choose. |
| Stop sounds | Stops the sounds that macros play. |
| Media button | Play or pause, next track, previous track, stop, mute, volume up or volume down. |
| App volume | Sets or mutes the volume of one app only. See [Buttons](FEATURES-DEVICEMACRO.md#buttons). |
| Wait for sound | Waits until one of the sounds on your list is heard, such as the sound of a game or a program. |
| Text to speech | Reads a text aloud with the voice and on the sound device that you choose. |

- **Audio > Wait for sound** listens to everything that a sound device plays, to a microphone or to one window only. The sounds in its list are only for that step: **Record** one while it plays, or **Add file**. Of each, the loudest sound is kept, at most 3 seconds, and the macro goes on as soon as one of them is heard. When the time limit runs out, the macro stops, goes on or goes to a label.
  - **Threshold Level** tells how well a sound must match, and each sound has its own. Press **Listen** and let the sound play: the monitor draws how well the chosen sound matches, and you can drag the orange line to where only the right sound reaches it.
  - The name of the sound that was heard goes to the variable `sound`, or another one that you choose, so **IF variable** can do different things for different sounds. When the time runs out, the variable stays as it was.
  - **Play sounds on** is where you hear the sounds of the list when you press **Play**. The macro itself does not play them.
  - A sound counts from when the macro comes to the step, and not while the macro is paused. The sounds are compared on your computer, in the same way as in [SoundMacro](README.md#soundmacro), and nothing is sent anywhere. The device is listened to only while the step waits.
- **Audio > Text to speech** uses the voices of Windows, and each of them reads its own language. Add more in the settings of Windows, in **Time & language > Speech**. The text can have variables, such as `{answer}`. The macro goes on when all is said, or at once without **Wait until all is said**. Your text is not sent anywhere.

### ClipMacro steps

| Step | What it does |
| --- | --- |
| Record sound | Starts, pauses or stops recording a device. The recording can be opened in ClipMacro, or cleaned and saved to a folder. |
| Play the latest clip | Plays the newest recorded clip. |

More in [Recording clips](FEATURES-CLIPMACRO.md#recording-clips).

### Device

| Step | What it does |
| --- | --- |
| Device profile | Changes the profile of a device or of all, or checks which one is active. |
| IF device is connected | Plays the steps inside when the device that you choose is connected, or with IF False when it is not. A device that is disabled in DeviceMacro is not connected. |
| IF battery level, IF battery is charging | See [Computer](#computer). |

**Device profile** has three choices at the top of its window:

| Choice | What it does |
| --- | --- |
| Is profile active | An IF: plays the steps inside when a device, SoundMacro or VoiceMacro has the profile, or when everything has it. It is in the IF menu too, and works in REPEAT IF and REPEAT UNTIL. |
| Change profile | Changes the profile of one device, SoundMacro or VoiceMacro. The others keep theirs. |
| Change all to profile | Gives every device, SoundMacro and VoiceMacro the same profile, like the home page. |

- The next step waits until the profile has changed.
- The steps follow a profile that you rename. If it is deleted, the macro stops at the step and tells why.
- [Automatic profiles](FEATURES-DEVICEMACRO.md#automatic-profiles) treat the change like one made by hand.
- If you bring the macro to another computer, choose the profile again there.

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

### Variables

| Step | What it does |
| --- | --- |
| Create a variable | Makes a place with a name for a text or a number. |
| Set a variable | Gives it a new text, or what is on the clipboard. |
| IF variable | Plays the steps inside if a variable is what you choose, compared with a text or a number. |
| Calculate | Puts the answer of a calculation in it. |
| Save a variable to a file or the clipboard | Writes its value there. The file can be a text, Word (`.docx`) or Excel (`.xlsx`) file. |
| Data list | Gives it the next line of a list or a text file every time. |

- **Variables** keeps texts and numbers under a name while macros play. **Create a variable** makes one, **Set a variable** gives it a text or what is on the clipboard, and **Calculate** puts the answer of a calculation in it, such as `{count} + 1`. **Save a variable** puts it on the clipboard or in a file, which can be made if it does not exist. **Data list** gives a variable the next line of a list or a text file every time, for example inside a REPEAT.
  In the texts, names, paths and web addresses of other steps, write the name in braces, such as `{count}`, or press **Insert a variable**. A name that is not a variable stays as it is. PowerShell commands are left alone, so that a text from outside never runs as a command. All macros share the variables, and the values are gone when DeviceMacro closes.
  Steps that find a pixel, an image, a text, a code or an object make their own variables for the place that they find, such as `{pixel_x}` and `{pixel_y}`, and the next step of the same kind gets `{pixel2_x}` and `{pixel2_y}`. The names are at the end of the step's line, and every list of variables tells which step each one comes from. When nothing is found, the old values stay.
  The **{ }** button beside a number, such as X, Y, a time or the rounds of a REPEAT, puts a variable or a calculation there, such as `{pixel_x} + 10`. If the rounds of a REPEAT come out as 0, its steps are not played. **IF variable** compares a variable with a text or a number.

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
| REPEAT UNTIL | Repeats them until a condition is so, and plays them at least once. |
| REPEAT for each line | Plays them once for each line of a text file or a list. The line goes to a variable. |
| END REPEAT | Ends the steps that are repeated. |
| Leave the REPEAT | Goes on from END REPEAT at once. |

- **Repeat > REPEAT IF** repeats the steps up to END REPEAT only as long as a condition is so. Give the most rounds at the top (0 is no limit), choose one of the IFs from the menu, and its settings come below it. **Check the IF** says when: **On every repeat** ends the repeating when the condition is not so any more, and **Only the first time** plays all the rounds or none.
- **Repeat > REPEAT UNTIL** repeats the steps up to END REPEAT until a condition is so, such as an image is found, a window is open or a variable is at least 10. It uses the same IFs as REPEAT IF, but checks after every round, so the steps are played at least once. **At most** limits the rounds (0 is no limit).
- **Repeat > REPEAT for each line** plays the steps up to END REPEAT once for each line of a text file, or of a list that you write in the step. The line goes to a variable, `line` at first, so the steps inside can use it as `{line}`. The file is read when the repeating begins. Empty lines at its end do not count, and if there are no lines, the steps are not played. **Leave the REPEAT** ends it early.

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
| Show a Windows notification | Shows a notification of Windows, and goes on at once. |
| Comment | A note for yourself. It does nothing. |

- **Other > Show a Windows notification** has a title, a text and a choice to come without a sound. It comes to the corner of the screen and then waits in the notification center of Windows, and it never stops the macro. While Do not disturb is on, it goes straight to the notification center. If you turn off the notifications of DeviceMacro in the settings of Windows, **Test** tells so.

## A macro as a program

Right-click a macro in the Macro Recorder and choose **Compile macro to exe**. It makes one exe file that plays the macro when you open it and then closes itself. It works on other Windows computers too, also without DeviceMacro.

- It plays the way **Play** does with the **Playback** settings at that moment: repeats, speed, blocking the keyboard and mouse, and so on. The shortcut of Play / Stop, normally F10, stops it, and so does **Stop** on the bar that comes up after 3 seconds. The shortcuts of Pause and Stop work too, if you have set them. If it can't go on, it tells why.
- The macros that it runs, the sounds that it plays and those that it waits for come along. Other files and programs that its steps use must be on the computer. Sounds play on the output that Windows uses, unless a **Text to speech** or **Voice command Yes or No** step has its own.
- The keys go to the window in front, which is usually the folder where you opened the file. Begin the macro with **Activate or close a window** or **Open a file or program** if it types something.
- Steps that need a device or a connection of DeviceMacro can't be in it: mouse DPI, Launchpad, Stream Deck, headset, the Steam Controller's mouse and keyboard, device profiles and checking a device, OBS, Discord, and recording sound or playing the latest clip. DeviceMacro tells which ones they are.
- Steps that wait for your voice download the speech model (490 MB) on a computer that does not have it. A voice, microphone or sound device that you chose must be on that computer too.
- The file is about 32 MB, because all of DeviceMacro is in it. It does not follow later changes of the macro: compile it again.
- It is not signed, so Windows may warn on another computer: choose **More info**, then **Run anyway**. Some antivirus programs may stop it.
- Anyone who has the file can find out what the macro does and types, so do not share one that has a password in it.
