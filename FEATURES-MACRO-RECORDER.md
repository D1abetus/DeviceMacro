# Macro Recorder features

Every function and every step of the **Macro Recorder** in [DeviceMacro](README.md), and what each does.

Other lists: [DeviceMacro](FEATURES-DEVICEMACRO.md) · [MacroPad](FEATURES-MACROPAD.md) · [ClipMacro](FEATURES-CLIPMACRO.md) · [ImageMacro](FEATURES-IMAGEMACRO.md) · [VideoMacro](FEATURES-VIDEOMACRO.md) · [SoundMacro](README.md#soundmacro) · [VoiceMacro](README.md#voicemacro) · [Supported devices](SUPPORTED-DEVICES.md)

![A macro with two branches side by side](docs/images/macro-recorder.png)

**On this page**

- **Using it:** [The recorder](#the-recorder) · [Record and play](#record-and-play) · [Folders and macros](#folders-and-macros) · [Editing steps](#editing-steps) · [Block mode](#block-mode) · [Branches](#branches) · [Debug](#debug) · [Settings](#settings) · [Starting a macro by itself](#starting-a-macro-by-itself) · [Auto clicker, abbreviations and the wheel menu](#auto-clicker-abbreviations-and-the-wheel-menu) · [A macro as a program](#a-macro-as-a-program)
- **Steps:** [Mouse](#mouse) · [Keyboard and text](#keyboard-and-text) · [Wait](#wait) · [Screen](#screen) · [Programs and files](#programs-and-files) · [Computer](#computer) · [Web and network](#web-and-network) · [Audio](#audio) · [User input and messages](#user-input-and-messages) · [Devices](#devices) · [Apps](#apps) · [Variables](#variables) · [IF and ELSE](#if-and-else) · [Repeat](#repeat) · [Macro](#macro)

## The recorder

| Function | What it does |
| --- | --- |
| Record (F9) | Records what you do with the keyboard and mouse until you stop it. |
| Play and Stop (F10) | Play the open macro, and stop it. |
| Pause and Resume | Make the macro or the recording stand still, and go on from the same place. |
| Step menus | Are on the left with their names. **«** above them leaves only the pictures, and **»** brings the names back. |
| Steps | Are cards in the color of their menu, with keys, times and other values in boxes, and with lines that show what is inside an IF or REPEAT. They get smaller by themselves when the macro does not fit in the window, or as you choose in **Settings > Look**. |
| Buttons of a step | The selected step has **Play** (only that step, once), **Edit**, **Copy** and **Delete** on its own line. |
| Plus between the steps | Keep the mouse between two steps, and press **+** to add a new one right there. |
| Glow while playing | When the window is in sight while the macro plays, the step that is played glows green, and below the list is which step and round it is. |
| Debug | Plays the macro one step at a time (F11) and shows the values of the variables. |
| Settings > Shortcuts | Has the keys for recording, playing, pausing and stopping, and tells when a key is already used for something. |
| Folders | Keep the macros in order, each with its own color and icon. Macros are shown as cards or rows, and can be searched, starred, dragged and sorted. |
| Right-click menu | Renames, duplicates, deletes, moves or exports a macro, or makes a program of it. |
| Shortcut | Gives the macro keys that play it in any program. |
| Events | Starts the macro by itself when a program opens or closes, a device is connected or disconnected, a file changes, appears or is gone, at a clock time, or when something else happens in the computer. |
| Block mode | Shows the steps as boxes that are joined with lines, instead of a list. |
| Edit buttons | Copy, paste, cut, delete, edit, undo, redo and select all for the steps. |
| Right-click menu of the steps | Plays from a step or only the selected ones, turns steps off, makes a group of them, and more. See [Editing steps](#editing-steps). |
| Check | Tells before playing what is missing in the macro or may not be meant, such as an image that is not chosen or a REPEAT that never ends. Click a line to see the step. |
| Search (Ctrl+F) | Finds a step from all the menus by its name or another word for it, and adds it to the macro. |
| Run time | Tells how long one round of the macro takes. |
| Settings > Playback | Repeats, speed, blocking the keyboard and mouse, pausing when you move the mouse, pausing or stopping when the computer is locked, keeping the window in sight and the Mouse Path Overlay. |
| Mouse Path Overlay | Draws the mouse movements of the macro on the screen. |
| Bar at the top of the screen | Shows which macro is running and which round is going on. Pauses and stops the macro or the recording. |
| Export and Import | Save macros to a file and bring them in again, for example to share them. See [Backup](FEATURES-DEVICEMACRO.md#backup). |
| Examples | Ready macros to begin from, such as an autoclick or reading text from the screen. |
| Tools | Has the [auto clicker, the text abbreviations and the wheel menu](#auto-clicker-abbreviations-and-the-wheel-menu). |
| [Compile macro to exe](#a-macro-as-a-program) | Makes a program that plays the macro, also on a computer without DeviceMacro. |

## How the recorder works

### Record and play

- Open a macro and press **Record** or F9. The window steps aside, and everything you do is recorded until you press F9 again.
- **Play** or F10 plays the macro, and **Stop** or F10 stops it. While the macro or a sound that it started plays, Play is **Pause**, and then **Resume**. Each button shows its shortcut.
- **Settings > Record** has two more ways to record clicks. **Count the spots from the corner of the window in front** makes the macro work also when the window has been moved. **Smart recording** takes a small picture at each click, and the macro then finds the button by its picture also when it has moved. Both are off until you turn them on.
- **Tidy up** makes a recording shorter: keys become texts, long pauses get shorter and useless movements go away. You see how many steps are left before you accept it.
- **Pause** makes the macro stand still, also in the middle of a wait. Its sounds are quiet, the keys it holds are up, and nothing is blocked. A step that has begun to open or run something finishes it first. When you pause a recording, what you do is left out until you resume.
- The buttons and shortcuts are for what was started in the Macro Recorder. The same macro goes on when a device's button, its own shortcut, SoundMacro or VoiceMacro has started it. **Stop all macros** stops everything.
- After a click on Play the window stays in sight, and the keys go to the program behind it. A macro that uses the mouse or looks at the screen needs the window out of the way, unless you turn on [Keep the window in sight while playing](#playback-settings).
- **Run time**, at the bottom, is how long one round takes at the macro's own speed. **Random**, in brackets, is the longest that it can take with its random times. Steps that wait for something, such as a window, are not counted, and then it says **at least**.
- Changes are saved by themselves. **Save** or Ctrl+S saves at once and tells that it is done.

> [!WARNING]
> A recording holds everything you type, passwords too, as plain text on this computer.

### The bar at the top of the screen

- While you record, a small bar has **Pause** and **Stop**. A similar bar comes up while a macro runs or its sound plays.
- It shows what started the macro and its name, such as **SoundMacro Sound fish1: fish** or **DeviceMacro M705 thumb button: A**, and the round: **Round 1/30**, or only **Round 1** when the macro goes on until stopped.
- A macro played in the Macro Recorder brings it up at once when it is known to last 3 seconds or more. Others bring it up after 3 seconds, so short ones do not make it flash.
- It leaves the keyboard to the program in front, moves to a corner when the macro uses the middle of the top edge, and can be dragged. A game that uses exclusive full screen covers it.

### Folders and macros

- Every macro is in a folder: **General**, one for each device, one for words, one for sounds, or your own. A macro made from a device's button goes to that device's folder.
- **The folders are on the left** with the number of their macros, and **All macros** is above them. The **⋯** button of the open folder, or a right-click, renames it, deletes it or changes its **color and icon**.
- **Empty folders** are behind a line of their own, which is closed until you click it. It opens also when you drag a macro over it.
- **A macro is a card** with its name, a picture for each kind of step, its number of steps, how long it takes and when it was last edited. Badges tell what starts it: a shortcut, an event, a device's button, VoiceMacro, SoundMacro, or the start of Windows. Keep the mouse over a badge to see which words or sounds. Press it to change the shortcut or event, or to go straight to the button that plays the macro.
- The two small buttons at the top right change between **cards and rows**.
- **Play** on a card plays the macro without opening it, in the same way as in the editor. The card of a running macro glows, whatever started it, and its Play is Stop.
- **Search** finds macros by name in every folder. **The star** makes a macro a favourite, and favourites are always first.
- **Drag a macro** to another folder, or to another place among the macros. The order is then **My own order**.
- **Check many macros** by clicking them with Ctrl, or by drawing a box that begins beside them. Checked macros are dragged together.
- One click on a macro shows its buttons at the bottom: Edit, Rename, Shortcut, Events, Duplicate, Move to, Export and Delete. A double click opens it.
- **Right-click a macro** for a menu with the same choices, and with Add to favourites, Select all and [Compile macro to exe](#a-macro-as-a-program). On a checked macro the menu is for all the checked ones.
- A duplicate has no events and no shortcut, because one shortcut can play only one macro.
- **Examples**, beside **Create**, has ready macros. Each tells what it does and what to change in it, and it becomes a macro of your own in the open folder.
- **Recycle bin** shows when there are deleted macros. They can be taken back for 30 days. Buttons that used a macro do not get it back by themselves.

### Editing steps

- Double-click a step to change it. Drag over many to select them, and drag the selected ones to move them.
- The buttons beside **Save**, and these keys, work on the selected steps. Copied steps can be pasted into another macro.

  | Key | What it does |
  | --- | --- |
  | Ctrl+C, Ctrl+X, Ctrl+V | Copy, cut, paste |
  | Delete | Delete |
  | Enter | Edit. With many steps selected, it gives all their waits the same time. |
  | Ctrl+Z, Ctrl+Y | Undo, redo |
  | Ctrl+A | Select all |
  | Ctrl+D | Turn the steps off or on |
  | Ctrl+G | Make a group |
  | Ctrl+B | Stop here in Debug |
  | Ctrl+H | Find and replace |

- **Turn off** leaves a step in the macro but it is not played. An IF, a REPEAT or a group is turned off with all that is inside it.
- **A group** puts steps together under a name and a color of your own, and it closes to one line. It changes nothing in how the macro plays.
- **Play from here** and **Play the selected steps**, in the right-click menu, play only a part of the macro.
- **Find and replace** changes the same text, key, image or color in every step at once, and tells first how many steps have it.
- **Older versions** has how the macro was before you changed it, the 10 latest. Undo takes back also going to an older version. They are kept only on this computer, and not in backups.
- **The settings of a step** are in frames by subject, such as **Where to search**, **When the image is found** and **If it is not found**. Some settings show only when the choice that they belong to is on. Without a **Time limit** the step waits as long as it takes. On a low screen the settings are scrolled, and **Test**, **OK** and **Cancel** stay in sight.
- **The arrow after the line number** closes an IF or REPEAT to one line and opens it again. A closed block is selected, moved, copied and deleted as a whole. On **Move the mouse as recorded** the arrow shows every movement of the recording, with its spot on the screen and its time.

### Block mode

**Block mode**, on the second row, shows the same macro as boxes that are joined with lines. **List** beside it brings the list back.

![A macro as boxes in Block mode](docs/images/block-mode.png)

- The boxes go to their places by themselves, one under the other. ELSE, END IF and END REPEAT have no boxes, because the lines tell the same.
  - **IF** has a line for **YES** and one for **NO**.
  - **REPEAT** has **LOOP** for the steps inside it, whose last one goes back to it, and **DONE** for what comes after.
  - A dashed line goes to a label, or out of a REPEAT.

| To do this | Do this |
| --- | --- |
| Move a box | Drag it, or many selected ones together. It stays there, also when you open the macro again, and the others make room for it. |
| Put all boxes back in order | Press **Arrange**. Undo takes back a move too. |
| Add a step after a box | Click the dot that a line leaves from, or right-click the box. |
| Add a step somewhere else | Right-click the empty area. The new box comes there, and it plays after the selected box, or last when none is selected. |
| Choose which box plays next | Drag from a dot to another box. A box further on moves there with everything inside it. To an earlier box the macro goes back with a **Label** and **Go to label**. |
| Change, copy or delete a box | Double-click it for its settings, or right-click it. Copying and deleting an IF or REPEAT takes all that is inside it, which has a dashed edge. |
| Select many boxes | Drag over the background. |
| Zoom | Turn the mouse wheel. |
| Move the view | Hold the right or middle button of the mouse and drag. The area has no edges. |
| See all boxes again | Press the button with four corners, or Home. |

### Branches

A branch is a second list of steps that plays at the same time as the first one. One can hold a key while the other clicks. A macro can have many branches.

**Making one**

- **Add branch**, beside **Block mode**, puts a new list beside the first one, and the line **Start branch** to the first list, after the selected step or last. The branch begins when the macro comes to that line.
- Click a list to use it. It gets a blue edge, and new steps, recordings and the buttons are for it. Drag the line between two lists to make one wider.
- A branch **starts only from its line**. Drag **Start branch** to where the branch should begin: at the top it begins with the macro.
- The top of each list tells which line starts it. When it says **no step starts this**, the branch does not play. There you also name the branch, or remove it with the lines that start it. Undo brings a removed branch back.
- **Drag steps from one list to another:** select them and drag them over the other list, where a blue line shows the place. An IF or REPEAT goes with all that is inside it. In **Block mode**, let a box go on another box to play it after that one, or on the empty area to play it last.

**How branches play**

- **Pause** and **Stop** are for all the branches, and the macro ends when all of them have ended. **Stop this macro** in any branch ends all of them, and so does a step that fails. With repeats, the next round begins when all have ended.
- There is only one mouse and one keyboard, so the branches take turns. A click, a movement, a shortcut or a typed text is finished before another branch presses anything. Only keys and buttons that are held for a time go on meanwhile.
- Give each click its own place on the screen, because another branch can have moved the mouse.
- The branches share the variables. Labels are only for the steps of the same branch. A key that a branch holds comes up when that branch ends.
- In **Block mode** the branches are side by side too, each with its own Start box. **Debug** goes through the steps of the first list, and the others play on while it does a step.
- Branches made before version 0.48 began with the macro, so they get their line at the top and play as before.

**A branch when the time runs out**

- Every step with a time limit can start a branch when the time runs out. Tick **Start a branch then** under **When the time runs out** and choose the branch, or let the step make a new one, which is called **Time out**.
- This list does at the same time what you chose for it: goes on with the next step, goes to a label or stops. Stopping then ends only this list, and the others go on.
- The same choice is in **Change app volume** when the app is not open, and in **Run PowerShell command** when the command fails.

### Debug

**Debug** plays the macro one step at a time, once. A window shows the step that was done, the one that comes next, and the values of all variables. Those that the last step changed are orange.

- **Step** or F11 does the next step, **Resume** plays on without stopping until you press **Pause**, and **Stop** ends it. The next step is also marked in the list.
- **Stop here in Debug** puts a mark on a step. **Resume** then plays up to that step and waits there.
- A macro that another one runs is gone through step by step too.
- If the macro can't go on, the window tells which step failed and why. The last values stay until you close it.
- Between the steps, the keys that the macro holds are up and its sounds play on. The keyboard and mouse are never blocked in Debug.
- If the macro uses the mouse, use F11, so that the mouse stays where the macro left it. F11 belongs to other programs when nothing is being debugged.

### Settings

**Settings**, when a macro is open, has the playback, what is recorded, the look and the shortcuts.

#### Playback settings

These are for **Play** in the Macro Recorder. How a device's button plays the macro is chosen for that button, above its macro folders: once, repeat while held, start and stop, or keep the keys down.

| Setting | What it does |
| --- | --- |
| Repeats and speed | How many times and how fast the macro plays. |
| Blocking the keyboard and mouse | Keeps your own keys and clicks out while the macro plays. First a window warns about it, lets you change the shortcut that stops the macro, and asks you to test it. |
| Pausing when you move the mouse | Pauses the macro when you take the mouse. |
| When the computer is locked (Win + L) | The macro is stopped, paused or keeps playing, with its sounds. At first it is stopped. |
| Keep the window in sight while playing | The window stays also when the macro uses the mouse or looks at the screen. Off until you turn it on. |
| Mouse Path Overlay | Draws the macro's mouse movements on the screen. Off until you turn it on. |

**When the computer is locked**

- If you choose **Keep playing**: Windows takes no clicks or keys while it is locked, so a macro that uses them ends with an error.
- A paused macro waits after unlocking until you press **Resume**, and then goes on from where it was.
- Macros that a device, a shortcut or an event has started are not changed by this.

**Keep the window in sight while playing**

- The clicks go through the window to the program behind it, and the steps that look at the screen see what is behind it.
- Your own clicks go through too, so stop the macro with the bar at the top of the screen or with the shortcut.
- Screenshots, screen recordings and shared screens leave the window out while such a macro plays. That needs Windows 10 version 2004 or newer.

**Mouse Path Overlay**

- All the movements to come are blue from the start, and turn orange as the macro makes them. A ring shows a click.
- Both sides of an IF are drawn. Random movements are drawn as the area that the mouse stays in: the more random they are, the larger the area.
- Places that are found on the screen, or in a window that the macro opens first, are not known before, so they only come up in orange.
- The path stays for 2 seconds after the macro has ended, and each round draws a new one.
- **Mouse path**, at the top of an open macro, shows all the movements in blue without playing, until you press it again. It follows the changes that you make.
- Clicks go through it, and steps that look at the screen do not see it. Screenshots, screen recordings and shared screens leave it out too, and a game that uses exclusive full screen covers it. It needs Windows 10 version 2004 or newer.

#### Shortcuts

| Shortcut | At first |
| --- | --- |
| Record / Stop | F9 |
| Play / Stop | F10 |
| Debug: next step | F11 |
| Record / Pause, Play / Pause, Record, Play, Stop, Pause, Stop all macros | Empty until you set them |

- They work while a macro is open, also inside another program.
- If a shortcut is already used for something, a window tells where. **Cancel** changes nothing, **Swap** gives your old shortcut to the other one, and **Unbind** leaves the other one without.

### Starting a macro by itself

**Shortcut**, when a macro is chosen, gives it keys that play it in any program: once per press, or until you press them again. No macro has a shortcut until you add one.

**Events**, beside it, makes the macro start by itself. A macro can have many events, and any of them plays it once. Each has a check mark that turns it off without removing it.

| Event | Good to know |
| --- | --- |
| Program opens or closes | Choose an open window or write the name, such as chrome. It opens when the first window or process of the program starts, and closes when the last one has ended. A program that stays by the clock has not closed. |
| Device connects or disconnects | The devices of DeviceMacro, and every other device in a USB port, such as a memory stick. For USB devices the model counts, so another one of the same model does the same. A wireless device that goes to sleep may count as disconnected. The first 15 seconds after the computer wakes up are left out. |
| File changes, appears or is gone | A folder can be chosen too, and it changes when something right in it does. A file that has never been there appears and does not change, and it appears when no program writes to it any more. |
| Computer is unlocked or locked | Signing in after a restart is not unlocking. For that, see **Settings > Windows** on the home page. |
| Clock time | At a time of the day, on every day or on the weekdays that you choose. A time that went by while the computer was off or asleep is not made up for. |
| Every few minutes | Again and again with the time that you choose between, also only on some weekdays. |
| Clipboard changes | When something is copied. |
| Battery is low | A device of DeviceMacro or the computer itself goes down to the charge that you choose. |
| Wi-Fi connects or disconnects | Any network, or the one that you choose. |
| Nobody uses the computer | The keyboard and mouse have not been used for as many minutes as you choose. |
| Computer wakes up | After sleep. |

- Events work while DeviceMacro is running, also from the tray, and are noticed in a second or two.
- What was so already when DeviceMacro started does not play anything. Nothing starts while a macro is recorded.
- What happens while the macro plays, and for 2 seconds after it, does not start it again. Two macros can still start each other over and over: turn off an event of one of them.
- Macros that you import come with their events turned off.

### Auto clicker, abbreviations and the wheel menu

**Tools**, above the macros, has three things that work without making a macro.

- **Auto clicker** clicks again and again: which button, how often, how many times, and where the mouse is or at one spot. Its shortcut starts and stops it while the window is open.
- **Text abbreviations** turn a few letters, such as `;address`, into a longer text, or play a macro. They are off until you turn them on, because DeviceMacro then sees the keys that you press in every program. Nothing that you type is saved or sent.
- **The wheel menu** is a circle of eight macros at the mouse. Hold its shortcut, point at a macro and let go. A button of a device opens it with the step **Open the wheel menu**.

## Steps of macros

The pictures on the left of the Macro Recorder add these steps. They are here in the same order. Some menus have smaller menus beside them, and here those are before the name, such as **Files > Copy, move or delete a file**.

Some steps can do many things. What the step does is chosen at the top of its window, such as **Find**, **Wait** or **IF** for an image, and below it are the settings of that choice. What you have already given, such as the image or the window, stays when you choose another. An IF that is already in a macro stays an IF, because the steps up to its END IF belong to it.

**Search**, the magnifying glass above the pictures, or Ctrl+F, finds a step from all the menus. Write a part of its name, its menu or another word for it, such as **loop** for REPEAT. Beside each step is the menu it is in. It also finds the choices of a step on their own, such as **Restart**, and then that one is chosen in the window. Click a step to add it, or choose it with the arrow keys and press Enter.

An **IF** step plays the steps between it and END IF only when something is so. With **IF True** that is when it is so, and with **IF False** when it is not.

### Mouse

| Step | What it does |
| --- | --- |
| Mouse click | Clicks, double-clicks, presses down, releases or holds a mouse button. It can move the mouse to a spot first. |
| Move mouse | Moves the mouse to a spot, counted from the corner of the screen or of the active window. The spot and the way there can be random. |
| Drag with the mouse | Presses a button at one spot and lets go at another, such as to move a file or to draw a box. The way takes as long as you choose. |
| Mouse wheel | Turns the wheel up, down, left or right. |
| Change mouse speed (DPI) | Changes the speed of a supported mouse. |

### Keyboard and text

| Step | What it does |
| --- | --- |
| Press key | Presses, holds or releases a key, also together with Ctrl, Shift, Alt or Win. |
| Press a shortcut | Presses many keys together. |
| Type text | Types a text at the speed that you choose. It is saved as plain text, so do not put passwords there. |
| Type a hidden text | Types a text, such as a password, that is kept encrypted for your Windows user. It never shows in the macro, the log or a variable, and it is left out of backups, exported macros and compiled programs. |
| Type date or time | Types the date or time of that moment in the format that you choose. |
| Clipboard > Set or clear the clipboard | **Set text** puts a text on the clipboard. **Clear** empties it. |
| Clipboard > Paste from the clipboard | Pastes what is on the clipboard. |
| Clipboard > Wait for a change on the clipboard | Waits until something is copied. It is also in [Wait](#wait), which tells more. |
| Clipboard > IF clipboard text | Plays the steps inside if the clipboard equals or contains a text, or is empty. |

### Wait

| Step | What it does |
| --- | --- |
| Wait for a time | **Duration** waits for a time, and a random time can be added. **Clock time** waits until the clock shows a time, such as 08:30, on any day or on the days that you choose. |
| Wait for a key or mouse button, Wait for a voice command | Also in [User input and messages](#user-input-and-messages), which tells more. |
| Wait for sound | Also in [Audio](#audio), which tells more. |
| Wait for a window or program | Waits until a window appears or is gone, or until a program is running or has closed. |
| Wait for a file or folder | Waits until a file or folder changes, exists or is gone. |
| Wait for a change on the clipboard | Waits until something is copied. |
| Wait for a branch to end | Also in [Macro](#macro), which tells more. |
| Wait for Wi-Fi signal strength | Also in [Web and network](#web-and-network), which tells more. |
| Screen > Wait for pixel color, Wait for an image, Wait for an object | The same steps as in [Screen](#screen), with **Wait** chosen. |
| Screen > Wait for a change on the screen | Waits until something changes in an area of the screen, in the active window or on the whole screen. |

All but **Wait for a time** can have a time limit, and you choose what happens when it runs out: the macro stops, goes on or goes to a label.

#### Waiting for a change

- Changes are counted from when the macro comes to the step. If the step before it presses keys, clicks or opens something, they are counted from before that one. So Ctrl + C followed by **Wait for a change on the clipboard** works however fast the program copies.
- **On the screen:** the **Threshold Level** is how much a color may differ, and you also choose the smallest part of the area, in percent, that must change. Choose a small area, because clocks and animations are changes too. The windows of DeviceMacro and what happens while the macro is paused do not count.
- **On the clipboard:** anything that is copied counts: texts, pictures, files, and also the same text again. What you copy while the macro is paused does not count.
- **In a file or folder:** the step can also wait until no program writes to the file any more, such as for a big file that is still being copied. A folder changes when a file right in it does.

#### Wait for a clock time

- It takes times like 08:30, 08:30:15 and 8:30 PM, and the time can come from a variable.
- If the time has passed today, the macro waits until tomorrow or goes on at once, as you choose.
- It can be only for some weekdays, a day of the month or a date, and by the clock of another time zone, in the same way as [IF time or day](#date-and-time). When a date with a year has passed, the macro stops or goes on at once.
- The speed of the macro does not change it. The computer must be awake.

### Screen

| Step | What it does |
| --- | --- |
| Find pixel color | **Find** looks for a color on the screen and can move the mouse there. **Wait** waits until one place on the screen gets a color, or changes to another. **IF** plays the steps inside if one place on the screen has a color. |
| Find image | **Find** looks for an image on the screen and can move the mouse there. **Wait** waits until an image appears, or until it is gone. **IF** plays the steps inside if the image is on the screen. |
| Find or read text (OCR) | **Find** reads the text on the screen, looks for yours and can move the mouse there. **IF** plays the steps inside if the text is on the screen. **Read all text** saves all the text in an area, which you can draw while the macro plays. |
| Find or read barcode / QR code | **Find** looks for a code on the screen, saves what it says and can move the mouse there. **IF** plays the steps inside if a code is on the screen, any code or one that says what you choose. **Read from an area** reads a code from an area, which you can draw while the macro plays. |
| Find or recognize objects | **Find** looks for things such as people, animals or cars on the screen and can move the mouse there. **Wait** waits until one appears, or until it is gone. **IF** plays the steps inside if one is on the screen. **Tell what is there** tells and saves what is in an area, which you can draw while the macro plays. |
| Wait for a change on the screen | Waits until something changes in an area of the screen, in the active window or on the whole screen. [Wait](#wait) tells more. |
| Take a screenshot | Saves a picture of the screen, a window or an area. |
| Record the screen | Starts, pauses or stops a video of a screen, the active window or an area. It is saved, and can open in VideoMacro. More in [Recording the screen](FEATURES-VIDEOMACRO.md#recording-the-screen). |
| Make a QR code | Makes a QR code of a web address or a text, and saves it as a picture or shows it on the screen. |
| Take a picture with the camera | Takes a picture with the webcam and saves it. |

#### What these steps share

- **Where to search:** the whole screen, the active window or an area that you choose. The smaller the area, the faster the step.
- **Move the mouse:** **Find** and **Wait** can move the mouse to what was found, straight or by a random way.
- **Many found:** when there are many texts, codes or objects, you choose which one counts, such as the first from the top, bottom, left or right, the one nearest to the center or to the mouse, or a random one.
- **User capture:** you draw the area yourself while the macro plays. The screen goes darker, and you drag over the area. The time limit tells how long the macro waits for you to begin, and what it does when the time runs out: stop, go on or go to a label. Esc or a right click gives up and does the same.
- **Saving:** what is read goes to the clipboard, a variable or a file. If nothing is found, what was saved before stays as it is.
- **Time limit:** without one, **Wait** waits as long as it takes. With one, you choose what happens when the time runs out.
- **IF** looks once. To wait for something, choose **Wait**, or put the IF in **REPEAT UNTIL**.
- **Test** tells what was found.
- Everything is recognized on your computer, and nothing on the screen is sent anywhere. The windows of DeviceMacro itself are left out when texts, codes and objects are looked for.

#### Find pixel color

- **Pick a color** takes both the color and the place under the mouse.
- **Wait** waits until the pixel at a chosen place gets a color, or changes to another one.

#### Find image

- Capture the image from the screen or choose a file: PNG, JPG, BMP, GIF, WebP or ICO, at most 600 x 600 pixels. The macro keeps its own copy, so the file can go.
- See-through parts of the image match anything. JPG changes colors a little, so it may need a bigger **Threshold Level**.
- **The red frame** in the preview limits what is looked for. Drag its edges or corners to resize it, its middle to move it, or outside it to draw a new one. **Whole image** brings all of it back.
- **Wait** waits until the image appears, or until it is gone. It can also look only at the image's own place.
- The image must be the same size as on the screen, unless **Find it in other sizes too** is on.

**Find it in other sizes too** finds the image also when it is from half to double its size. Use it if a program changes the size of its pictures, or if the scaling or zoom is not the same as when the image was captured.

- An image of the same size is still looked for first.
- **At least % alike** tells how much an image of another size must look like the wanted one. 80 is usual, and **Test** tells how alike the found one is, or what came nearest. Programs that draw small text with sharp edges can need less, such as 70.
- Two images that differ only a little, such as two lines of text with other numbers, can be taken for each other. For texts, **Find or read text (OCR)** is better.
- Looking through a whole screen takes about half a second, or longer on a large screen.
- It can't be used with **Only the coordinate**, or for an image that is all one color.

#### Find or read text (OCR)

- **Find** and **IF** look for the texts on your list. If many of them are there, the one that is highest in the list counts. Move them with the arrows or by dragging. **Test** tells what was found, or what was read instead.
- **Read all text** saves all the text in an area. **Clean text** takes out extra spaces and stray marks such as | and •, and joins sentences and words that were cut at the end of a line.
- The text recognition is a part of Windows. It reads the first of your Windows languages that it knows. Small, decorated or very pale text can be misread, and a small area is read better than the whole screen.

#### Find or read barcode / QR code

- It reads QR codes, the barcodes of products (EAN and UPC), Code 128, Code 39, Data Matrix, Aztec, PDF417 and others, also when they are turned. QR codes can also be light on dark, but barcodes with stripes must be dark on light.
- **Find** saves what the code says. **Variable** opens the list of your variables, and you can make a new one there. With **File** you choose whether the content is added to the end or replaces what is in the file, and whether the file is made if it does not exist.
- **IF** is true for any code, or only for one that says exactly your text or contains it. If there are many codes, one that fits is enough. What the code says goes to a variable, such as `{code_text}`.
- **Read from an area** takes the topmost code if there are many.
- A web address in a code is not opened.

#### Find or recognize objects

- **Find**, **Wait** and **IF** look for things such as people, animals, cars and chairs. Tick the ones you look for, or none to find any of them.
- Choose the spot that the mouse goes to from a picture: the middle, a side or a corner, or **Random spot**.
- **Save variable** saves **X and Y**, such as `{object_x}` and `{object_y}`, from a spot that you choose from a picture. It can also save the **Object area** in pixels: `{object_left}`, `{object_top}`, `{object_width}` and `{object_height}`. When there are many, the saved one can be another than the one that the mouse goes to.
- The number of the things can go to one more variable, such as `{object_count}`, which is 0 when nothing was found.
- **Wait** looks again and again, which takes power from the computer, so a small area helps.
- **Tell what is there** tells what is in one part of the screen, such as "horse: 5, person: 1". You can save the names and numbers, only the names, or only how many there are, and a window can show the answer too.

Good to know:

- These steps know 80 common things, and nothing else. For the buttons and icons of programs, use **Find image** and **Find or read text (OCR)**.
- Photos and videos work best. Drawn or small things can be missed or taken for something else. **At least % sure** sets how easily something counts.
- The first use downloads the network that does this from GitHub (101 MB). After that it works without the internet.

#### Take a screenshot

- It saves the whole screen (all screens together), the active window, a chosen area or **User capture** as PNG, JPG, WebP or BMP. The time limit of **User capture** is 30 seconds at first, and no picture is saved if you give up.
- The folder is yours to choose, and is `DeviceMacro screenshots` in your Pictures when you don't.
- The file gets the name you write, and after it the date and time, only the time, a number, letters or something random, such as `Screenshot_1`. It never replaces another file.
- **After the picture** has **Save file**, **Open ImageMacro** or both. With only **Open ImageMacro** the picture is not saved until you save it there.
- **Open as minimized** leaves the window on the taskbar, so that it does not come in front of a game. **Open in** chooses a **Tab** in the ImageMacro window that was opened last, or a **New window** for each picture. When only the main window is open, a tab gets a new window too.
- A macro that opens ImageMacro can't be compiled to a program of its own.

### Programs and files

| Step | What it does |
| --- | --- |
| Open a file or program | Opens it, also with parameters or as administrator. |
| Windows > Change a window | **Activate or close** brings a window to the front, or closes it. **Move or resize** puts it in its place, in the size that you choose. **Minimize or maximize** does that, or restores it. **Always on top** keeps it on top of all the others, or stops that. **See-through** makes it see-through, as much as you choose, or solid again. |
| Windows > Wait for a window or program | Waits until a window appears or is gone, or until a program is running or has closed. |
| Windows > IF window or program is open | **Window** plays the steps inside if a window is open, or if it is the one in front. **Program** plays them when a program is running, also in the background without a window. |
| Files > Copy, move or delete a file | Copies or moves a file to a folder, or puts it in the Recycle Bin. A file with the same name in the folder is replaced. |
| Files > Read a file to a variable | Puts what a text file or an Excel file has in a variable. |
| Files > List the files of a folder | Puts the names of the files in a variable, one on each line, for **REPEAT for each line**. You can take only some of them, such as `*.png`. |
| Files > Make a folder | Makes a folder, and the ones above it if they are missing. |
| Files > Zip or unzip | Packs a file or folder to a zip file, or takes the files out of one. |
| Files > Read or write Excel | **Read** takes a cell, a whole row or the number of the last row from an Excel file. **Write** writes to a cell, a row or a new row at the end. |
| Files > Wait for a file or folder | Waits until a file or folder changes, exists or is gone. [Wait](#wait) tells more. |
| Files > IF file or folder exists | Plays the steps inside if a file or folder exists. |

#### Read or write Excel

- Excel does not have to be installed. For writing, the file must not be open in it. Colors, other cells and formulas stay, and Excel works the formulas out again when it opens the file.
- The cells of a row that is read are in `{row_A}`, `{row_B}` and so on. Dates come like `2027-01-31`.
- **REPEAT for each line** can go through the rows of an Excel file in the same way.

#### Change a window

- **Move or resize:** set the window where you want it once, press **Capture** or F2, and the macro takes it there every time.
- **Always on top** and **See-through** change to the other way each time by default, so one button turns them on and off. You can also choose one way. See-through goes from 1 to 90 percent. Both stay until a macro changes them back or the window is closed, also when DeviceMacro closes.
- Without a program and title, **Minimize or maximize**, **Always on top** and **See-through** use the window in front.
- They can't change the window of a program that runs as administrator, unless DeviceMacro does too. A few programs take care of their own see-through, and then the macro stops there and tells it.

### Computer

| Step | What it does |
| --- | --- |
| Shut down, sleep or lock | **Shut down** and **Restart** begin after 10 seconds. **Sleep**, **Lock** and **Log out** happen at once. |
| Print | **Print file** prints a PDF, a picture, a text file or another document. **Print page** prints what shows in the active window on one page. |
| Change virtual desktop | Changes, makes or closes a virtual desktop of Windows, or opens Task View. |
| Set wallpaper | Changes the background picture of the Windows desktop. |
| On-Screen Keyboard on or off | Opens or closes the On-Screen Keyboard of Windows. |
| Run PowerShell command | Runs one or many lines in Windows PowerShell without a window. |
| CPU, GPU and RAM | **Save to a variable** saves how busy the processor, the graphics card or the memory is, or the temperature of the graphics card. **IF** plays the steps inside when that is above or below a number that you choose. |
| IF battery | **Battery level** plays the steps inside when the battery of a device or of the computer is below or above a charge that you choose. **Battery is charging** plays them when it is on the charger. |
| IF computer is idle | Plays them when the keyboard and mouse have not been used for a time. |
| Display and sleep > Screen brightness | Sets the brightness of the screens that take orders from the computer. |
| Display and sleep > Turn the screen off | Until the mouse or keyboard is used. |
| Display and sleep > Dark mode on or off | Changes Windows and its programs between dark and light. |
| Display and sleep > Keep the computer awake | The computer and the screen do not go to sleep, until the step lets them again or DeviceMacro closes. |
| Date and time > IF time or day | Plays them when the clock is between two times, on the days that you choose. |
| Date and time > Save the time zone | Saves the time zone of the computer, or its difference from UTC, to a variable. |

The IF steps work in **REPEAT IF** and **REPEAT UNTIL** too. Put a **Wait** inside the REPEAT when it waits for something, such as a battery to be charged.

#### Shut down, sleep or lock

- Shutting down and restarting begin after 10 seconds, the others at once. Open programs can still ask about unsaved work.

#### Print

- **Print file** goes to the printer that you choose in its settings, or to the default printer of Windows. DeviceMacro itself prints PDF files, pictures (PNG, JPG, BMP, GIF, WebP) and text files, one picture to a page. Other files, such as Word documents, are printed by the program that they belong to, if it can do it.
- **Print page** leaves out what must be scrolled to. To print a whole web page or document, use the program's own printing, such as with a **Press a shortcut** step of Ctrl + P.
- A button does not repeat a macro that prints.

#### Change virtual desktop

- It goes to the next or previous desktop of Windows or to one by its number, makes a new one, closes the open one or opens Task View.

#### Set wallpaper

- The picture can be PNG, JPG, BMP or GIF. It is placed with the same choices as in Windows: fill, fit, stretch, tile, center or span.
- It goes to all screens or to one of them, counted from the left. **Set it now** tries it at once.
- The wallpaper stays until something changes it, so keep the picture where it is.

#### On-Screen Keyboard on or off

- By default it changes to the other way each time, so one button does both. With only **On** or **Off** nothing happens if it is so already.
- The next step waits until the keyboard has opened or closed.

#### Run PowerShell command

- It runs a command, or many lines of them, in Windows PowerShell without a window.
- **Run as administrator** is off until you turn it on, and then Windows asks for permission every time. A button does not repeat a macro that has such a command.
- With **Wait until it is done** the next step waits for the command, and you choose whether the macro stops, goes on or goes to a label if it fails.
- Stopping the macro also ends the command and the programs it has started, but not a command that runs as administrator.

#### CPU, GPU and RAM

- The numbers are the same as in the Task Manager: CPU %, GPU %, RAM % and the GPU temperature in degrees Celsius. The temperature of the processor is not there, because it needs a driver.
- **Save to a variable** saves only the number, such as 45, to the variable `cpu`, `gpu`, `ram` or `gpu_temp`, or another one that you choose. The next steps can use it, such as `{cpu}` in a message.
- When Windows does not tell the number, such as the temperature of some graphics cards, **IF** is not true, and **Save to a variable** stops the macro and tells it.
- The first step takes about a second, because that is how long the measuring lasts. **Test** shows the number now.

#### IF battery

- It is for the wireless mice, keyboards and headsets that DeviceMacro shows a charge for, and for the computer's own battery. It is also in the Devices menu.
- **Any device** means that one of the connected devices is enough, such as any of them below 20%.
- When the charge is not known, such as when the device is off, the condition is not so, and then **IF False** plays its steps.
- **Test** shows the charge now. Some devices tell it only in big steps, and the old M705 only while a button set in the app is used.

#### IF computer is idle

- It counts from the last time you pressed or moved something. What the macros of DeviceMacro press does not count, so a macro can keep looking. Game controllers, and device buttons that only start macros, do not count as use.
- **Test for 5 s** tells if a device moves by itself, because then the computer is never idle.

#### Date and time

- **IF time or day** is true from the first time up to the second one, such as from 08:00 to 16:00. From 22:00 to 06:00 goes over midnight, and the night belongs to the day when it began. Without times the whole day counts.
- The days are every day, the weekdays that you choose, a day of the month or a date. A date without a year, such as 24.12., is every year.
- The times and the date can come from variables, and the clock can be in another time zone. **Test** tells if it is so now.
- **Save the time zone** saves the name that Windows has for it, such as `FLE Standard Time`, or its difference from UTC now, as `+02:00` or as `120` minutes. It goes to the variable `time_zone`, or another one that you choose.

### Web and network

| Step | What it does |
| --- | --- |
| Open a web address | Opens a page in your browser. |
| IF network or server works | **Internet or network** plays the steps inside when the internet, any network or a network cable is connected. **Wi-Fi** tests whether any Wi-Fi network, or the one that you choose, is connected. **Ping server** asks a server whether it answers. **DNS check** tests whether DNS gives an IP address for a name, and saves the address. |
| Wi-Fi | **On or off** turns it on, off or the other way, like the button in Windows. **Connect** connects to a network that Windows has saved. |
| Wi-Fi signal strength | **Save to a variable** saves the strength of the Wi-Fi signal in percent. **Wait** waits until the signal is strong or weak enough. **IF** compares it. |
| Bluetooth | **On or off** turns it on, off or the other way. **Connect a device** connects paired headphones, speakers and other sound devices, and waits for the others. **IF connected** tests whether any Bluetooth device, or the one that you choose, is connected. |
| Find Wi-Fi networks | **Save a list** saves the networks near the computer to a variable. **IF found** tests whether the network that you choose, or any saved one, is near. |
| Find Bluetooth devices | **Save a list** saves the devices near the computer to a variable. **IF found** tests whether the device that you choose, or any paired one, is near. |
| Wake another computer | Wakes a computer of your network with Wake-on-LAN. |
| Send an e-mail | Sends an e-mail, also with a picture of the screen or a file. |

#### IF network or server works

- **Internet or network** looks at what Windows knows and sends nothing. To test the connection itself, choose **Ping server**.
- **Ping server** asks a server, by its name or IP address, whether it answers.
  - You choose how long the answer is waited for, 4 seconds at first. The same server is pinged at most once a second.
  - Some servers never answer a ping, although they work, so try yours with **Test**.
  - In **REPEAT IF** or **REPEAT UNTIL** it can wait until a server is back.
- **DNS check** tests whether DNS gives an IP address for a name, such as `google.com`.
  - It asks the DNS server of your network every time, so an old answer in the memory of Windows or a line in the hosts file does not count.
  - The address goes to the variable `dns_ip`, so the next steps can use it as `{dns_ip}`. You can change the name or leave it empty. When no address comes, the variable keeps what it had. **Test** shows the address.

#### Wi-Fi and its signal strength

- **Connect** needs no password, because it uses what Windows has saved. Connect to a new network once in Windows first. The next step begins when the network has given the computer an address.
- **Wi-Fi signal strength** compares the signal with at least, at most or between the percents that you give. The percent goes to the variable `wifi_signal`, or another one that you choose. It is 0 when Wi-Fi is off or not connected.

#### Bluetooth

- **Connect a device** works for devices that are paired with the computer. Windows lets programs connect only sound devices. Others, such as mice and controllers, connect by themselves when you turn them on, and the step waits for that.
- Turning Bluetooth off also cuts a Bluetooth mouse and keyboard.

Connecting to Wi-Fi or a Bluetooth device is tried again until the time limit, 30 seconds at first, runs out. Then the macro stops, goes on or goes to a label. **Choose** lists the saved networks and the paired devices.

#### Find Wi-Fi networks

- **Save a list** saves one line for each network, the strongest first: only the name, or also the signal strength, the security, whether Windows has saved it and the address, with tabs between. You can take only the saved networks, or only those with one kind of security. Hidden networks are left out.
- To go through the networks, write only the variable, such as `{wifi_networks}`, as the lines of **REPEAT for each line**.
- A scan takes up to 4 seconds, and the last scan of Windows can be used instead.
- **IF found** tests whether a network is near, connected or not, and can save its signal strength to a variable.
- Windows counts looking for networks as using your location, so both choices need its permission in Windows, in **Privacy & security > Location**. DeviceMacro does not save or send your location.

#### Find Bluetooth devices

- **Save a list** takes about half a minute, and saves the names, or also whether they are paired and their addresses.
- **IF found** answers sooner for a device that is paired.
- Devices are found when they are connected, or on and set to be found. Paired phones, headphones and other ordinary Bluetooth devices answer also without that, but paired mice and other low energy devices are found only when they are connected.

#### Wake another computer

- It sends the Wake-on-LAN message to the MAC address of a computer. Write its name or IP address while it is on, and **Find the MAC address** gets the address.
- Both computers must be in the same network, and the other one best with a cable. Wake-on-LAN must be on in its BIOS and in the settings of its network card in Windows.
- The message goes only to your own network and nobody answers it. To wait until the computer is on, use **REPEAT UNTIL** with **Ping server**.

#### Send an e-mail

- **By itself, from my account** sends it through the server of your own e-mail service. Gmail, iCloud and Yahoo need an app password, which you make in the security settings of your account.
- **I press Send in my e-mail program** opens a ready message in the program that Windows uses for e-mail. Outlook.com and Hotmail work only this way, and it has no attachments.
- The password is kept encrypted for your Windows user, and it does not go to backups or exported macros.
- The connection to the server is always encrypted, and nothing goes anywhere else.

### Audio

| Step | What it does |
| --- | --- |
| Play or stop sounds | **Play a sound file** plays it at the volume that you choose. It can start over until it is stopped, come and go slowly, and stop the other sounds of its group. **Play the latest clip** plays the newest clip that ClipMacro recorded. **Stop sounds** stops the sounds that macros play. |
| Record sound | Starts, pauses or stops recording a device. The recording can be opened in ClipMacro, or cleaned and saved to a folder. If the macro has a **Stop** step for it, the recording also ends when the macro ends or is stopped before that step. Without one it goes on until you stop it. **Stop by itself after a time** in the **Start** step needs no **Stop** step: the recording lasts that time, at most an hour, also when the macro ends before it. More in [Recording clips](FEATURES-CLIPMACRO.md#recording-clips). |
| Save the last 30 seconds | Saves what was heard just now as a clip. It has to be turned on first, see [The last 30 seconds](FEATURES-CLIPMACRO.md#the-last-30-seconds). |
| Wait for sound | Waits until one of the sounds on your list is heard, such as the sound of a game or a program. |
| Text to speech | Reads a text aloud with the voice and on the sound device that you choose. |
| Media and volume keys | Play or pause, next track, previous track, stop, mute, volume up or volume down. |
| Change app volume | Sets or mutes the volume of one app only. See [Buttons](FEATURES-DEVICEMACRO.md#buttons). |
| Change the computer's volume | Sets or mutes the volume of the whole computer. |
| Mute the computer's microphone | Mutes the microphone that Windows uses, or turns it on again, in every program. |
| Change the sound device | Changes the speakers, headphones or microphone that Windows uses. Microsoft gives no official way for programs to do this, so an update of Windows could end it. |

#### Wait for sound

- It listens to everything that a sound device plays, to a microphone or to one window only. The macro goes on as soon as one of the sounds on the list is heard. When the time limit runs out, the macro stops, goes on or goes to a label.
- The sounds in the list are only for that step: **Record** one while it plays, or **Add file**. Of each, the loudest sound is kept, at most 3 seconds.
- **Threshold Level** tells how well a sound must match, and each sound has its own. Press **Listen** and let the sound play: the monitor draws how well the chosen sound matches, and you can drag the orange line to where only the right sound reaches it.
- The name of the sound that was heard goes to the variable `sound`, or another one that you choose, so **IF variable** can do different things for different sounds. When the time runs out, the variable stays as it was.
- **Play sounds on** is where you hear the sounds of the list when you press **Play**. The macro itself does not play them.
- A sound counts from when the macro comes to the step, and not while the macro is paused. The device is listened to only while the step waits.
- The sounds are compared on your computer, in the same way as in [SoundMacro](README.md#soundmacro), and nothing is sent anywhere.

#### Text to speech

- It uses the voices of Windows, and each of them reads its own language. Add more in the settings of Windows, in **Time & language > Speech**.
- The text can have variables, such as `{answer}`. It is not sent anywhere.
- The macro goes on when all is said, or at once without **Wait until all is said**.

### User input and messages

| Step | What it does |
| --- | --- |
| Ask the user | **Text** shows a question with a text field. **Yes or No** is an IF that plays the steps inside by your answer, and **Yes or No by voice** listens to it. **List** lets you choose one of your lines, **File or folder** a file or a folder, **Date or time** a day, a clock time or both, **Duration** hours, minutes and seconds, and **Color** a color. Your answer goes to a variable. |
| Speech to text | Writes down what you say. **Type it** types the text into the program in front, **Save to a variable** saves it to a variable, and **Save to a file** writes it to a text file, a Word file or an Excel file. |
| Wait for a key or mouse button | Waits until you press any key or mouse button, or the one that you choose. |
| Wait for a voice command | Waits until you say one of the words on your list. |
| Show a message | **Window** shows a text in a window, and the macro goes on when you close it. **Windows notification** shows a notification of Windows, and the macro goes on at once. |
| Open the wheel menu | Opens the circle of macros at the mouse. |

All but the message can have a time limit. When it runs out, the macro stops, goes on or goes to a label, as you choose.

#### Ask the user

The macro waits until you answer and press OK. If you press Cancel, it does the same as when the time runs out. The answer goes to a variable, or another one that you choose, and the next steps can use it, such as `{answer}`.

| Question | Variable | Good to know |
| --- | --- | --- |
| Text | `answer` | You can give an answer that is in the field at first. |
| List | `choice` | A line can have a variable in it, and a variable with many lines brings all of them to the list. The arrow keys and Enter, or a double click, choose a line. |
| File or folder | `file` | You can allow only some file types, such as png and jpg, and say which folder is open at first. You can also write or paste the path. |
| Date or time | `date` | The format, such as `2027-01-31` or `31.1.2027 14:30`, tells what is asked and how it is saved. |
| Duration | `duration` | At most 24 hours. You choose what is there at first and how it is saved: in milliseconds, seconds or minutes, or like `0:01:30`. **Wait** takes milliseconds: press **{ }** beside its number and choose the variable, and the macro waits as long as you chose. |
| Color | `color` | The color is saved as `#RRGGBB`, such as `#FF0000` for red. |

**Yes or No** adds an IF block. With **IF True** the steps inside are played when you answer Yes, with **IF False** when you answer No, and with **ELSE** between them you have steps for both.

- It is also in the IF menu, and in **REPEAT IF** and **REPEAT UNTIL**, for example to ask after every round whether to go on.
- Closing the question is a No. When a time limit runs out, the answer is No, the macro stops or it goes to a label.

**Yes or No by voice** is the same kind of IF block, but you say the answer. The question comes in a window, which also has the buttons Yes and No, or is read aloud with a voice of Windows.

| Language | Yes | No |
| --- | --- | --- |
| English | yes, yeah, yep, sure, okay | no, nope, nah, no thanks |
| Finnish | kyllä, joo, juu, jep | ei, en, ei kiitos |

- An answer that has both is a No.

After the answer, the keyboard goes back to the program that had it before the question. The keyboard and mouse are not blocked while a question waits.

#### Speech to text

- It listens to the microphone that you choose, in English or Finnish, and ends when you have been silent for 2 seconds, or as long as you choose. The bar at the top of the screen says **Speak now** when the microphone is open.
- The text has capital letters and punctuation. **Small letters without punctuation** leaves them out, which suits searches and **IF variable**.
- The time limit is for beginning to speak. If you say nothing in time, the variable stays as it was.

**Type it** types what you say where the cursor is, in the program in front.

- It can save the text to a variable too. A space comes after the text, so that the next one does not join it, unless you turn that off.
- When a button or a shortcut started the macro, pressing it again ends the speech at once. The same is in the menu of every [button](FEATURES-DEVICEMACRO.md#buttons), without a macro.

**Save to a variable** puts the text in `dictation`, or another variable that you choose, and the next steps can use it as `{dictation}`, for example to search the web with it.

**Save to a file** writes the text to a file, and can save it to a variable too.

- The end of the file's name tells what it is: `.docx` is a Word file, `.xlsx` an Excel file, and others, such as `.txt`, are text files.
- Each time, the text goes to the end of the file: on a new line, as a new paragraph in Word, or as a new row in the first column of the first sheet in Excel. What else is in the file stays as it was. You can also replace what is in the file.
- Word and Excel don't have to be installed, but the file must not be open in them meanwhile. If the file can't be written to, the macro stops before it listens.

#### Wait for a voice command

- It listens to the microphone that you choose until you say one of your words. A word can also be a short phrase, and forms that mean the same go together with a comma, such as `stop, halt`.
- What you said goes to the variable `command`, or another one that you choose, as the first form of that word, so **IF variable** can do different things for different words.
- When none of your words is heard, **Test** tells which one was nearest and how well it matched.

#### About the voice steps

- **Threshold Level**, in **Wait for a voice command** and **Yes or No by voice**, sets how exact the match must be, as in VoiceMacro. Make it higher if the step reacts to other words, and lower if it does not hear yours.
- **Also react when a word is part of a longer sentence** is on at first. Then a word counts in a sentence whatever the level is. Turn it off if the word must be said on its own.
- Speech is recognized on your computer and sent nowhere, in the same way as in [VoiceMacro](README.md#voicemacro).
- The first use downloads the speech model (490 MB) from GitHub, unless VoiceMacro has it already. Press **Test** in the step once before you need it.
- The microphone is open only while the step listens, and the time limit begins when it starts to listen. What you say while the macro is paused does not count.

#### Show a message

- **Windows notification** has a title, a text and a choice to come without a sound. It comes to the corner of the screen and then waits in the notification center of Windows, and it never stops the macro.
- While Do not disturb is on, it goes straight to the notification center. If you turn off the notifications of DeviceMacro in the settings of Windows, **Test** tells so.

### Devices

| Step | What it does |
| --- | --- |
| Device profile | Changes the profile of a device or of all, or checks which one is active. |
| IF device is connected | Plays the steps inside when the device that you choose is connected, or with IF False when it is not. A device that is disabled in DeviceMacro is not connected. |
| IF battery | See [Computer](#computer). |
| Change a headset setting | Changes the noise control, the equalizer, your own voice in the headset or the volume of the microphone of an [Arctis Nova Pro Wireless](FEATURES-DEVICEMACRO.md#arctis-nova-pro-wireless). |
| Change the lights of the keyboard | Colors or blinks the keys that you choose, or the whole keyboard, for a time or until the lights are given back. |
| Launchpad and Stream Deck > Change page | Opens the next or previous page of pads or keys, or the one that you choose. |
| Launchpad and Stream Deck > Lights and displays off (Stealth) | Turns the lights of the Launchpad or the displays of the Stream Deck off, or on again, while the pads and keys keep working. |
| Launchpad and Stream Deck > Change Launchpad pad color | Gives a pad another color and light. |
| Launchpad and Stream Deck > Play a light show on the Launchpad | Plays or stops a [light show](FEATURES-DEVICEMACRO.md#light-shows) that you have drawn. |
| Game controller > Press a controller button | Presses, holds or releases a button of a controller that games see. |
| Game controller > Move a controller stick | Moves the left or right stick in a direction, as far and as long as you choose. |
| Game controller > Sticks move the mouse, on or off | Makes the [sticks of your controller](FEATURES-DEVICEMACRO.md#sticks-as-a-mouse) move the pointer and scroll, or ends it. |
| Game controller > Steam Controller mouse mode on or off | Turns the mouse and keyboard of a Steam Controller on or off. |

Pressing a button and moving a stick need a driver. See [Game controllers](FEATURES-DEVICEMACRO.md#game-controllers).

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

### Apps

| Step | What it does |
| --- | --- |
| Office > Excel command, Word command, PowerPoint command, Teams command | Presses the shortcut of what you choose from the list of that program, such as Bold or New slide. |
| OBS > Switch the scene | Goes to the scene that you choose. |
| OBS > Mute or unmute a sound | Mutes a sound source of OBS, or lets it be heard. |
| OBS > Show or hide a source | Shows or hides a source. |
| OBS > Stream, record or replay | Starts or stops the stream, the recording, the replay buffer or the virtual camera. A recording can also be paused, and what the replay buffer has can be saved. |
| Discord > Send a message to a Discord channel | Writes to a channel, also with a picture of the screen or a file. |
| Discord > Mute or unmute the microphone | Mutes your microphone, or turns it on. |
| Discord > Deafen (stop hearing others) | Stops you from hearing the others, or lets you hear them again. |
| Discord > Change push to talk / voice activity | Changes between push to talk and voice activity. |
| Discord > Leave the call | Leaves the voice call. |

- **Office:** search or scroll the list, choose a command, and it goes to the macro. The program comes to the front first, and the macro stops there if it is not open. Without **Bring to the front first** the keys go to the window that is in front.
- The keys are those of the English Office. If yours uses others, change them in the same window.
- **OBS and Discord** are connected once. See [OBS and Discord](FEATURES-DEVICEMACRO.md#obs-and-discord).
- **Send a message to a Discord channel** needs only the webhook address of the channel, from its settings in **Integrations > Webhooks**. The address is kept encrypted for your Windows user, and it does not go to backups or exported macros.

### Variables

| Step | What it does |
| --- | --- |
| Create or set a variable | **Set** gives a variable a new text, or what is on the clipboard. **Create** makes one, a place with a name for a text or a number. |
| Calculate | Puts the answer of a calculation in it. |
| Change a text | Replaces, finds, splits or takes a part of a text, changes it to capital or small letters, takes off extra spaces or counts the letters. Finding and replacing can use a pattern (regex). |
| Next line of a list | Gives it the next line of a list or a text file every time. |
| Save a variable | Writes its value to a file or the clipboard. The file can be a text, Word (`.docx`) or Excel (`.xlsx`) file. |
| IF variable | Plays the steps inside if a variable is what you choose, compared with a text or a number. |

#### Using variables

- A variable keeps a text or a number under a name while macros play. All macros share the variables, and the values are gone when DeviceMacro closes. To keep a value, tick it in **Create variable**. **Settings > Variables** shows the kept ones. They are saved as plain text on this computer, and not in backups.
- In the texts, names, paths and web addresses of other steps, write the name in braces, such as `{count}`, or press **Insert a variable**. A name that is not a variable stays as it is.
- PowerShell commands are left alone, so that a text from outside never runs as a command.
- **Calculate** takes calculations such as `{count} + 1`.
- **Save a variable** can make the file if it does not exist.
- **Next line of a list** is made for the inside of a REPEAT.

#### Numbers and choices from variables

- **The { } button** beside a number, such as X, Y, a time or the rounds of a REPEAT, puts a variable or a calculation there, such as `{pixel_x} + 10`. If the rounds of a REPEAT come out as 0, its steps are not played.
- **Manual and Variable:** these are set by hand or from variables.
  - X and Y of the mouse, a pixel and a window, and the size of a window.
  - **A chosen area** of every step on the screen: one variable for the left, top, width and height. An area that another step saved is taken with one choice.
  - The color of a pixel, the key to press or wait for, the macro to run, start or stop, the profile and the printer. The variable has the name of the key, macro, profile or printer, or a color such as `#FF0000`.
  - The image to look for, which is read from a file, such as `{screenshot_file}`, at most 600 pixels wide and high.
- If the value does not fit, the macro stops there and tells why.
- A macro that takes the macro to run from a variable can't be compiled to an exe.

#### Variables that steps save

Tick **Save variable** in a step to save what it finds. It is off in new steps.

| Step | What it can save |
| --- | --- |
| Steps that find a pixel, an image, a text, a code or an object | **X and Y** from the spot that you choose, such as `{pixel_x}` and `{pixel_y}`, and the area, such as `{text_left}`, `{text_top}`, `{text_width}` and `{text_height}` |
| Steps that find texts and objects | Also how many there are, and which of those in the list was found |
| IF battery | The charge, and whether it is charging |
| CPU, GPU and RAM | The number |
| IF computer is idle | For how many seconds |
| Ping server | How many milliseconds the answer took |
| IF window or program is open, Wait for a window or program | The title, place and size |
| Wait for a key or mouse button | What was pressed |
| Run PowerShell command | What it writes, but not as administrator |
| Take a screenshot, Record sound, Record the screen | The saved file, which can be given to another step, such as **Copy, move or delete a file** |

- The next step of the same kind gets names with a number, such as `{pixel2_x}` and `{pixel2_y}`.
- The names are at the end of the step's line, and every list of variables tells which step each one comes from.
- When nothing is found, the old values stay.

### IF and ELSE

| Step | What it does |
| --- | --- |
| IF ... | The IF steps of the other menus, all in one place. Those of **Screen**, **Programs and files**, **Computer and devices** and **Network and Bluetooth** are in menus of their own beside it. |
| IF user answers | The question with Yes and No from [User input and messages](#user-input-and-messages). |
| ELSE | Begins the steps that are played when the IF is not so. |
| END IF | Ends the IF. |

### Repeat

| Step | What it does |
| --- | --- |
| REPEAT | **Times** plays the steps up to END REPEAT as many times as you choose, or until stopped. **IF** repeats them only as long as a condition is so. **UNTIL** repeats them until a condition is so, and plays them at least once. **For each line** plays them once for each line of a text file or a list, and the line goes to a variable. |
| Stop repeating (leave the REPEAT) | Goes on from END REPEAT at once. |
| END REPEAT | Ends the steps that are repeated. |

#### REPEAT IF

- It repeats the steps only as long as a condition is so. Give the most rounds at the top (0 is no limit), choose one of the IFs from the menu, and its settings come below it.
- **Check the IF** says when: **On every repeat** ends the repeating when the condition is not so any more, and **Only the first time** plays all the rounds or none.

#### REPEAT UNTIL

- It repeats the steps until a condition is so, such as an image is found, a window is open or a variable is at least 10. It uses the same IFs as REPEAT IF, but checks after every round, so the steps are played at least once.
- **At most** limits the rounds (0 is no limit).

#### REPEAT for each line

- The line goes to a variable, `line` at first, so the steps inside can use it as `{line}`.
- If the list is only the name of a variable in braces, such as `{wifi_networks}`, the steps are played for each line of its value.
- The file is read when the repeating begins. Empty lines at its end do not count, and if there are no lines, the steps are not played.

### Macro

| Step | What it does |
| --- | --- |
| Label | Marks a place in the macro. |
| Go to label | Goes on from that place. |
| Catch failures | Goes to a label when a later step fails, instead of stopping the macro. |
| Run another macro | **Wait for its end** plays another macro, and goes on when it has ended. **Beside this one** starts it and goes on at once, so both play at the same time. |
| Stop another macro | Stops a macro, whatever started it. |
| Stop this macro | Ends the macro with all its branches. |
| Write to the log | Writes a line of your own in the log of DeviceMacro. |
| Comment | A note for yourself. It does nothing. |
| Group of steps | Puts steps together under a name and a color. |
| Branches > Start branch | Starts a branch, whose steps play at the same time as the steps after this one. |
| Branches > Wait for a branch to end | Goes on when the branch has ended. |
| Branches > Stop a branch | Ends this branch or another one, and the others go on. |

- **Go to label** jumps up or down. Steps that have a time limit can also go to a label when the time runs out: choose **go to label** and then the label. When a label gets a new name, the steps that go to it follow.
- **Start branch** can make a new branch, which comes as an empty list beside the others. If the branch still goes on from the last time, it is not started again. When it has ended, it can be started again. See [Branches](#branches).
- **Catch failures** is for the steps after it in the same branch, also for those of a macro that they run, and for one failure. The next one stops the macro, unless the macro has come to **Catch failures** again. Why the step failed can be saved to a variable. Work that goes on beside the next steps, such as typing without waiting, is not caught.
- A macro started **beside this one** goes on also when this macro ends or is stopped. It plays once, and it is not started again while it still plays.

## A macro as a program

Right-click a macro in the Macro Recorder and choose **Compile macro to exe**. It makes one exe file that plays the macro when you open it and then closes itself. It works on other Windows computers too, also without DeviceMacro.

- It plays the way **Play** does with the **Playback** settings at that moment: repeats, speed, blocking the keyboard and mouse, and so on. The shortcut of Play / Stop, normally F10, stops it, and so does **Stop** on the bar that comes up after 3 seconds. The shortcuts of Pause and Stop work too, if you have set them. If it can't go on, it tells why.
- The macros that it runs, the sounds that it plays and those that it waits for come along. Other files and programs that its steps use must be on the computer. Sounds play on the output that Windows uses, unless a **Text to speech** or **Ask Yes or No by voice** step has its own.
- The keys go to the window in front, which is usually the folder where you opened the file. Begin the macro with **Change a window > Activate or close** or **Open a file or program** if it types something.
- Steps that need a device or a connection of DeviceMacro can't be in it: mouse DPI, Launchpad, Stream Deck, headset, the mouse mode of the Steam Controller, the lights of the keyboard, sticks as a mouse, device profiles and checking a device, OBS, Discord, recording sound, saving the last 30 seconds or playing the latest clip, a hidden text, an e-mail from your own account, and the wheel menu. DeviceMacro tells which ones they are.
- Steps that wait for your voice download the speech model (490 MB) on a computer that does not have it. A voice, microphone or sound device that you chose must be on that computer too.
- The file is about 32 MB, because all of DeviceMacro is in it. It does not follow later changes of the macro: compile it again.
- It is not signed, so Windows may warn on another computer: choose **More info**, then **Run anyway**. Some antivirus programs may stop it.
- Anyone who has the file can find out what the macro does and types, so do not share one that has a password in it.
