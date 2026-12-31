# DeviceMacro

Sets macros on the G-keys and changes every light of a Corsair K95 RGB Platinum, sets the buttons of Logitech G203, G305, G402, G403, G502, G900, G PRO Wireless, M705 and MX Master mice and of many Razer, SteelSeries and ASUS mice, the G-keys of a G915, the macro keys of newer Corsair keyboards, a Razer BlackWidow V4 Pro and keyboards of Keychron and Lemokey, a G27 wheel, the side buttons of a Corsair Scimitar and a Razer Naga Epic Chroma mouse, and the macro keys of a Microsoft SideWinder X4, looks after a Powerplay mat, turns a Novation Launchpad, an Elgato Stream Deck, a game controller, a steering wheel or a flight stick into a macro keyboard, and changes the settings of a SteelSeries Arctis Nova Pro Wireless, without iCUE, Razer Synapse, G HUB, Logi Options+, the Stream Deck app or SteelSeries GG.
It also runs macros when you say a word (**VoiceMacro**) or when a sound plays (**SoundMacro**).
It uses the USB and MIDI support built into Windows and installs no driver. Only macros that press a [game controller](#game-controllers) need one, which you install yourself.

## Supported devices

Keyboards, mice, game controllers, wheels, flight sticks, Launchpads, Stream Decks and more: see the **[list of all supported devices](SUPPORTED-DEVICES.md)**.

## Many devices at once

You can use many devices at the same time, also of the same make and the same model. Each has its own tab, buttons and settings, and the macros are shared. Hold the mouse pointer on a tab to see the name of the model. The second one of the same model is called "2".
A device that is seen for the first time starts with a copy of what the first one of its kind has, and from then on they are separate. A wheel or a flight stick copies only from one of the same model. DeviceMacro knows a device again by its own number, so it keeps its settings also in another USB port.

Some devices don't tell a number of their own, or can't be used many at once:

- Some devices without a serial number are known by their USB port, such as a G27 and other wheels, a SideWinder X4 and a Switch Pro controller on its cable. Two of the same model can swap settings if you swap their ports.
- Two Xbox controllers are known by the order in which Windows lists them, which can change when they are switched off and on. An Xbox controller is not used while a PlayStation, Switch Pro, 8BitDo (in its D mode), Logitech (switch on D) or Steam controller is, because other programs show those as Xbox controllers too.
- Of two old M705 (M-R0009) mice behind the same receiver, Windows does not tell whose thumb button was pressed. Give each its own receiver.
- The Naga Epic Chroma and the [mice whose buttons send keys](#razer-steelseries-and-asus-mice) all use the keys F13 to F24, so only one of them can have macros at a time.
- One Keychron or Lemokey keyboard, Naga, Powerplay mat, Arctis base station and one Steam Controller for each receiver is used at a time.

## Install it

1. Quit iCUE, Razer Synapse, G HUB, Logi Options+, the Stream Deck app, Launchpad Macro, Ableton Live and other software that uses the devices.
2. Download [DeviceMacro-Setup.exe](https://github.com/D1abetus/DeviceMacro/releases/latest/download/DeviceMacro-Setup.exe) and run it. The file is not signed, so Windows may warn: choose **More info**, then **Run anyway**.
   DeviceMacro is then in the Start menu. It is installed for your user only and needs no administrator rights.
3. The left edge has **Home**, **DeviceMacro** for the devices, **Macro Recorder** for making macros, **SoundMacro** for recorded sounds, **VoiceMacro** for spoken words and **[ClipMacro](#clipmacro)** for making sound clips. The arrow on top shrinks it to pictures.
   The row at the bottom of **Home** shows which macros are running and which devices are connected, with the battery of the wireless ones. The big red emergency button beside the logo stops every running macro and sound at once, and lets go of their keys and mouse buttons. The macros can be started again right after.
   The small button on each opens that part in a window of its own. Its place turns grey then, and a click there brings the window to the front. Closing the window puts the part back. Press the small button again for one more window. See [Many windows](#many-windows).
4. Each connected device that is supported gets its own tab at the top, with a picture of the device. Drag the tabs with the mouse to put them in the order you like. Its line turns green when it is connected. **Devices** lists everything that Windows sees, and below that the supported devices. It has the same marks as the [list of supported devices](SUPPORTED-DEVICES.md).
5. **Disable**, at the top right, lets go of the open device so that another program can use it. It stays disabled, also after a restart, until you press **Enable**. The other devices go on working.

To remove it, open **Settings > Apps > Installed apps** in Windows. Your macros and settings stay in `%APPDATA%\DeviceMacro`; delete that folder to remove them too.
`DeviceMacro.exe` in the [releases](https://github.com/D1abetus/DeviceMacro/releases/latest) is the same program without an installer. Both use the same settings.

The X button hides the window and keeps macros and lights running. To stop, right-click the tray icon and choose **Quit**.
The keyboard then goes back to the lights stored in its own memory.

## What it does

- **Lights:** color per key, the 19-part light bar, brightness, and Static, Breathing, Rainbow wave, Color cycle, Ripple from pressed keys, or Off.
- **Lights in the keyboard's memory:** save the lights to one of the keyboard's three profiles, and they show without the app.
- **Buttons:** click a key or mouse button on the picture, and a menu opens next to it: default, disable, a macro, a media button, a shortcut, a key or a mouse click.
- **All keys:** every key of a K95 and the other supported keyboards can be set, not only the G-keys. See [Ordinary keys](#ordinary-keys).
- **App volume**, under **Media buttons** in that menu and under **Sounds and media** in macros, sets the volume of one app with a slider. With **Mute** beside the slider it mutes the app instead, and the next press lets it be heard again. If the app is not open, or has not played anything yet, a macro stops, goes on or goes to a label, as you choose in the step.
- **Macros:** shared by all devices and kept in folders, which can be sorted by date or name. See [Macro Recorder](#macro-recorder).
  A macro can run once, repeat while held, start and stop, or keep its keys down while the button is held.
- **Profiles:** each has its own buttons and lights for every device, and its own words and sounds. Every device, SoundMacro and VoiceMacro chooses its own: the profile row changes only the device whose tab is open. A profile made anywhere is in the list of all of them. Choosing on the home page changes all at once, and the list there shows every connected device with its profile. The keyboard's profile key switches only that keyboard to the next one.
- **Automatic** on the profile row changes the profile by the program or game in front. Nothing changes until you add programs there and choose a profile for each. See [Automatic profiles](#automatic-profiles).
- The keyboard's brightness key steps the brightness, and its lock key turns the Windows key off and on.

**Settings** on the home page has seven tabs. **Sounds** has the sound settings of every part in one place: outputs, the audio input, VoiceMacro's microphone and what SoundMacro listens to. **Shortcuts** has the keys that start and stop VoiceMacro and SoundMacro, and the Macro Recorder's keys for recording, playing and stopping all macros. It tells when the same key is in two places. The keys can be changed on the parts' own pages too. **Connections** sets up [OBS and Discord](#obs-and-discord) and the [controller that macros press](#game-controllers). **Battery** has the level of the [battery warning](#good-to-know). **Theme** changes the colors of all windows at once: Dark, which is the first one, Black, Light, Blue, Purple, Green or Red. The pictures of devices and sounds stay dark in all of them. **Backup** is [below](#backup). **Windows** has the choice to open DeviceMacro when Windows starts. It is off until you turn it on. When it is on, you can also choose a macro that plays once right after that.
**Settings** on the profile row, when the keyboard is chosen, chooses the keyboard layout of the picture.

Normally only the G-keys, the profile, brightness and lock keys and the keys you have set on a K95 report to the app. It follows all keys only while an ordinary key is set on a SideWinder X4 or G915, while you record, while the Ripple effect is on, and while a macro that
waits for a key, pauses or blocks input is playing. Only a recording keeps the keys, and only in that macro.

## Many windows

Every part can be open in many windows at the same time. The small button beside its name on the left edge opens one more each time. When the left edge is small, right-click the picture.

- **DeviceMacro:** each window shows another device. A device is open in one window at a time, and its tab in the other windows brings that window to the front.
- **Macro Recorder:** each window edits a macro of its own, and they can play at the same time. The recorder's shortcuts are for the window that you used last. One macro is recorded at a time.
- **SoundMacro** and **VoiceMacro:** each window has its own source or microphone and its own **Listen**. The sounds, words and macros are the same in all of them. A new window starts with the source or microphone in **Settings > Sounds** on the home page, and what you choose in it is only for that window until you close it. The first window uses the settings of the home page itself. The shortcut stops all open windows when any of them listens, and otherwise starts them all. When two windows hear the same thing at the same time, its macro runs once. Closing an extra window stops its listening.
- **ClipMacro:** each window has its own recording or file.

## Automatic profiles

Press **Automatic** on the profile row, add a program and choose its profile. When its window comes to the front, the profile changes in about half a second.

- **Choose an open window** lists what is running. **Choose a file** takes a program that is closed, and **Write the name** works for both.
- With **Title contains**, only windows with that text in their title count. If two lines fit, the one with the longer text is used.
- **Changes it on** is **Everything** at first. Untick that to choose the devices, SoundMacro or VoiceMacro that the line changes. The others keep their profile. One program can have several lines, such as one profile for the keyboard and another for the mouse.
- **In all other programs** keeps the open profile until you choose one for them. It has the same choice of devices.
- The home page shows which profile each connected device, SoundMacro and VoiceMacro has. Choosing a profile there gives it to all again.
- A profile that you change by hand stays until another program comes to the front. The window of DeviceMacro itself changes nothing, so you can edit any profile.
- The profile does not change while you record, or while a settings window of DeviceMacro is open.
- Only the name and title of the window in front are looked at, and only while a program is on the list. They are not saved or sent anywhere.

## Macro Recorder

- Every macro is in a folder: **General**, one for each device, one for words, one for sounds, or your own. A macro made from a device's button goes to that device's folder.
- **Right-click a macro** in a folder for a menu: Edit, Rename, Duplicate, Delete, Move to (with the folders beside it), Select all, Export and [Compile macro to exe](#a-macro-as-a-program). On a checked macro the menu is for all the checked ones. A duplicate has no shortcut, because one shortcut can play only one macro.
- Open a macro and press **Record**, or F9. The window steps aside, and everything you do is recorded until you press F9 again. **Play**, or F10, plays it, and **Stop**, or F10, stops it. While the macro or a sound that it started plays, Play is **Pause**, and then **Resume**. Each button shows the shortcut that does the same. After a click on Play the window stays in sight and the keys go to the program behind it. A macro that uses the mouse or looks at the screen needs the window out of the way, and then only the Pause and Stop buttons stay. To keep the window in sight then too, turn on **Keep the window in sight while playing** in **Settings > Playback**.
- **Pause** makes the macro stand still, also in the middle of a wait, and **Resume** goes on from there. Meanwhile its sounds are quiet, the keys it holds are up, and nothing is blocked. A step that has begun to open or run something finishes it first. When you pause a recording, what you do is left out until you resume it.
- The buttons and shortcuts are for what was started in the Macro Recorder. The same macro goes on when a device's button, its own shortcut, SoundMacro or VoiceMacro has started it. **Stop all macros** stops everything.
- **Settings > Shortcuts** has **Record / Pause**, **Record / Stop** (F9), **Play / Pause**, **Play / Stop** (F10), **Record**, **Play**, **Stop**, **Pause** and **Stop all macros**. Those without a key here are empty until you set them. They work while a macro is open, also inside another program. If a shortcut is already used for something, a window tells where: **Cancel** changes nothing, **Swap** gives your old shortcut to the other one, and **Unbind** leaves the other one without.
- While you record, a small bar at the top of the screen has **Pause** and **Stop**. A similar bar comes up while a macro runs or its sound plays. It shows what started it and its name, such as **SoundMacro Sound fish1: fish** or **DeviceMacro M705 thumb button: A**, and which round is going on: **Round 1/30**, or only **Round 1** when it goes on until stopped. A macro played in the Macro Recorder brings it up at once when it is known to last 3 seconds or more, and others after 3 seconds, so short ones do not make it flash. The bar leaves the keyboard to the program in front, moves to a corner when the macro uses the middle of the top edge, and can be dragged. A game that uses exclusive full screen covers it.
- The pictures on the left add steps: keys, text, mouse, waiting, windows, programs, files, clipboard, finding a color or an image on the screen, screenshots, IF and REPEAT blocks, labels, sounds and more.
- Double-click a step to change it and drag over many to select them. Drag the selected ones to move them. The buttons beside **Save** copy, paste, cut, delete, edit, undo, redo and select all, and Ctrl+C, Ctrl+V, Ctrl+X, Delete, Enter, Ctrl+Z, Ctrl+Y and Ctrl+A do the same. Copied steps can be pasted into another macro. With many steps selected, **Edit** gives all their waits the same time.
- The arrow after the line number closes an IF or REPEAT to one line and opens it again. A closed block is selected, moved, copied and deleted as a whole. On **Move the mouse as recorded** the arrow shows every movement of the recording, with its spot on the screen and its time.
- **Run time**, at the bottom, is how long one round of the macro takes at its own speed, and **Random** in brackets the longest that it can take with its random times. Steps that wait for something, such as a window, are not counted, and then it says **at least**.
- **Settings**, when a macro is open, has the playback (repeats, speed, blocking the keyboard and mouse, pausing when you move the mouse, keeping the window in sight, the Mouse Path Overlay), what is recorded, and the shortcuts. Before the keyboard or mouse is blocked, a window warns about it, lets you change the shortcut that stops the macro, and asks you to test it. The playback settings are for **Play** here; how a device's button plays the macro is chosen for that button, above its macro folders: once, repeat while held, start and stop, or keep the keys down.
- **Keep the window in sight while playing**, in **Settings > Playback**, is off until you turn it on. The window then stays also when you play a macro that uses the mouse or looks at the screen, with Play or its shortcut. The clicks go through the window to the program behind it, and the steps that look at the screen see what is behind it. That goes for your own clicks too, so stop the macro with the Stop button at Play or with the shortcut. Screenshots, screen recordings and shared screens leave the window out while such a macro plays. Leaving it out needs Windows 10 version 2004 or newer.
- **Mouse Path Overlay**, in **Settings > Playback**, draws the macro's mouse movements on the screen while **Play** plays it, with a ring where it clicks. All the movements to come are there in blue from the start, and turn orange as the macro makes them. Both sides of an IF are drawn, and random movements as an area that the mouse stays in. The more random they are, the larger the area. Places that are found on the screen or in a window that the macro opens first are not known before, so they only come up in orange. **Mouse Path Overlay All**, at the top of an open macro, shows all of its movements on the screen in blue without playing it, until you press it again. It follows the changes that you make to the macro. It is off until you turn it on. The path stays for 2 seconds after the macro has ended, and each round draws a new one. Clicks go through it, and steps that look at the screen do not see it. Screenshots, screen recordings and shared screens leave it out too, and a game that uses exclusive full screen covers it. It needs Windows 10 version 2004 or newer.
- **Pixel color > Wait for pixel color** waits until the pixel at a chosen place of the screen gets a color, or changes to another one. **Pick a color** takes both the color and the place under the mouse. With a time limit you can choose what happens when the time runs out.
- **Image > Find an image** and **IF image is found** look for an image that you capture from the screen or choose from a file (PNG, JPG, BMP, GIF, WebP or ICO, at most 600 x 600 pixels). The image must be the same size as on the screen. See-through parts of it match anything. The macro keeps its own copy, so the file can go. JPG changes colors a little, so it may need a bigger **Accuracy**. The red frame in the preview limits what is looked for: drag its edges or corners to resize it, its middle to move it, or outside it to draw a new one. **Whole image** brings all of it back.
- **Repeat > REPEAT IF** repeats the steps up to END REPEAT only as long as a condition is so. Give the most rounds at the top (0 is no limit), choose one of the IFs from the menu, and its settings come below it. **Check the IF** says when: **On every repeat** ends the repeating when the condition is not so any more, and **Only the first time** plays all the rounds or none.
- **Labels > Label** marks a place in the macro, and **Go to label** jumps there, up or down. Steps that have a time limit can also go to a label when the time runs out: choose **go to label** and then the label. When a label gets a new name, the steps that go to it follow.
- **Variables** keeps texts and numbers under a name while macros play. **Create a variable** makes one, **Set a variable** gives it a text or what is on the clipboard, and **Calculate** puts the answer of a calculation in it, such as `{count} + 1`. **Save a variable** puts it on the clipboard or in a file, which can be made if it does not exist. **Data list** gives a variable the next line of a list or a text file every time, for example inside a REPEAT.
  In the texts, names, paths and web addresses of other steps, write the name in braces, such as `{count}`, or press **Insert a variable**. A name that is not a variable stays as it is. PowerShell commands are left alone, so that a text from outside never runs as a command. All macros share the variables, and the values are gone when DeviceMacro closes.
  Steps that find a pixel, an image, a text, a code or an object make their own variables for the place that they find, such as `{pixel_x}` and `{pixel_y}`, and the next step of the same kind gets `{pixel2_x}` and `{pixel2_y}`. The names are at the end of the step's line, and every list of variables tells which step each one comes from. When nothing is found, the old values stay.
  The **{ }** button beside a number, such as X, Y, a time or the rounds of a REPEAT, puts a variable or a calculation there, such as `{pixel_x} + 10`. If the rounds of a REPEAT come out as 0, its steps are not played. **IF variable** compares a variable with a text or a number.
- **Image > Find a text (OCR)** reads the text on the screen and finds the ones on your list. If many of them are there, the one that is highest in the list counts. Move them in the list with the arrows or by dragging. It looks at the whole screen, the active window or an area that you choose, and can move the mouse there, straight or by a random way. If the text is in many places, choose which one: the first from the top, bottom, left or right, the one nearest to the center or to the mouse, a random one, or do not move. **IF text is found** does the same as a condition. **Test** tells what was found, or what was read instead.
  The text recognition is a part of Windows, works on your computer and sends nothing anywhere. It reads the first of your Windows languages that it knows. Small, decorated or very pale text can be misread. A small area is read faster and better than the whole screen, and DeviceMacro's own windows are left out.
- **Image > OCR** reads all the text in one part of the screen and saves it to the clipboard, a variable or a file. With **User capture** you draw the area yourself while the macro plays: the screen goes darker, and you drag over the text. The time limit tells how long the macro waits for you to begin, and what it does when the time runs out: stop, go on with the next step or go to a label. Esc or a right click gives up and does the same. The other choices are the whole screen, the active window and an area that you choose beforehand. **Clean text** takes out extra spaces and stray marks such as | and •, and joins sentences and words that were cut at the end of a line. If there is no text, what was saved before stays as it is. The reading is the same as in **Find a text (OCR)**, on your computer.
- **Image > Find barcode / QR code** finds a code on the whole screen, the active window or an area that you choose, and saves its content to the clipboard, a variable or a file. **Variable** opens the list of your variables beside it, and you can also make a new one there. With **File** you choose whether the content is added to the end or replaces what is in the file, and whether the file is made if it does not exist. The step reads QR codes, the barcodes of products (EAN and UPC), Code 128, Code 39, Data Matrix, Aztec, PDF417 and others, also when they are turned. QR codes can also be light on dark, but barcodes with stripes must be dark on light. It can move the mouse to the code, straight or by a random way. If there are many codes, choose which one to take. With a time limit you can choose what happens when no code is found in time. **Test** tells what the code says. The reading works on your computer and sends nothing anywhere, and a web address in a code is not opened. DeviceMacro's own windows are left out.
- **Image > Scan barcode / QR code** reads a code from the area that you draw while the macro plays (**User capture**), the whole screen, the active window or an area that you choose beforehand. The time limit, giving up and saving work as in **OCR**, and the codes are the same as in **Find barcode / QR code**. If there are many codes, the topmost one is taken. If there is no code, what was saved before stays as it is.
- **Image > Find an object** finds things such as people, animals, cars and chairs in what is on the screen. Tick the ones you look for, or none to find any of them. It looks at the whole screen, the active window or an area that you choose, and can move the mouse there, straight or by a random way. If there are many, such as five horses in a picture, choose which one the mouse goes to: the one nearest to the center or to the mouse, the first from the top, bottom, left or right, or a random one. The place goes to variables, such as `{object_x}` and `{object_y}`, and the number of the things to one more if you want, such as `{object_count}`, which is 0 when nothing was found.
- **Image > Recognize objects** tells what is in one part of the screen, such as "horse: 5, person: 1", and saves it to the clipboard, a variable or a file. With **User capture** you draw the area yourself while the macro plays, as in **OCR**. You can save the names and numbers, only the names, or only how many there are, and a window can show the answer too.
  Both steps know 80 common things, and nothing else: the buttons and icons of programs are for **Find an image** and **Find a text (OCR)**. Photos and videos work best, and drawn or small things can be missed or taken for something else. **At least % sure** sets how easily something counts, and **Test** tells what was recognized. The first use downloads the network that does this from GitHub (101 MB). After that it works without the internet, and nothing on the screen is sent anywhere. The whole screen takes longer than a small area. DeviceMacro's own windows are left out.
- **Files > Run PowerShell command** runs a command, or many lines of them, in Windows PowerShell without a window. **Run as administrator** is off until you turn it on, and then Windows asks for permission every time. With **Wait until it is done** the next step waits for the command, and you choose whether the macro stops, goes on or goes to a label if it fails. Stopping the macro also ends the command and the programs it has started, but not a command that runs as administrator. A button does not repeat a macro that has one of those.
- **Computer** has **Shut down**, **Restart**, **Sleep**, **Lock**, **Log out**, **Virtual desktop**, **Print a file** and **Print page**. Shutting down and restarting begin after 10 seconds, the others at once, and open programs can still ask about unsaved work. **Virtual desktop** goes to the next or previous desktop of Windows or to one by its number, makes a new one, closes the open one or opens Task View. **Print a file** goes to the printer that you choose in its settings, or to the default printer of Windows. DeviceMacro itself prints PDF files, pictures (PNG, JPG, BMP, GIF, WebP) and text files, one picture to a page. Other files, such as Word documents, are printed by the program that they belong to, if it can do it. **Print page** prints what shows in the active window on one page of the chosen printer. What must be scrolled to is left out, so print a whole web page or document with the program's own printing, such as with a **Shortcut** step of Ctrl + P. A button does not repeat a macro that prints.
- **Office** has a page for **Excel**, **Word**, **PowerPoint** and **Teams** with what their shortcuts do, such as Bold, New slide or Microphone on or off. Search or scroll, choose one, and it goes to the macro. The program comes to the front first, and the macro stops there if it is not open; without **Bring to the front first** the keys go to the window that is in front. The keys are those of the English Office. If yours uses others, change them in the same window.
- **Web > Ping server** asks a server, by its name or IP address, whether it answers. It adds an IF block: with **IF True** the steps inside are played when the server answers, with **IF False** when it does not, and with **ELSE** between them you have steps for both. **REPEAT IF** has it too, for example to wait until a server is back. You choose how long the answer is waited for, 4 seconds at first. The same server is pinged at most once a second. Some servers never answer a ping, although they work, so try yours with **Test**.
- **Web > DNS check** tests whether DNS gives an IP address for a name, such as `google.com`. It is an IF block like **Ping server**: **IF True** when an address comes, **IF False** when it does not. It asks the DNS server of your network every time, so an old answer in the memory of Windows or a line in the hosts file does not count. **Test** shows the address. The step brings the variable `dns_ip` with it, and the address goes there, so the next steps can use it as `{dns_ip}`. You can change the name or leave it empty. When no address comes, the variable keeps what it had.
- **Windows > Move or resize a window** puts a program's window in its place. Set the window where you want it once, press **Capture** or F2, and the macro takes it there every time.
- **Image > Take a screenshot** saves a picture of the whole screen (all screens together), the active window or a chosen area as PNG, JPG, WebP or BMP. The folder is yours to choose, and is `DeviceMacro screenshots` in your Pictures when you don't. The file gets the name you write, and after it the date and time, only the time, a number, letters or something random, such as `Screenshot_1`. It never replaces another file.
- Changes are saved by themselves. **Save**, beside the macro's name, or Ctrl+S saves at once and tells that it is done.
- **Add shortcut**, on the right of each macro in the list, gives the macro keys that play it in any program: once per press, or until you press them again. No macro has a shortcut until you add one.
- A recording holds everything you type, passwords too, as plain text on this computer.

## A macro as a program

Right-click a macro in the Macro Recorder and choose **Compile macro to exe**. It makes one exe file that plays the macro when you open it and then closes itself. It works on other Windows computers too, also without DeviceMacro.

- It plays the way **Play** does with the **Playback** settings at that moment: repeats, speed, blocking the keyboard and mouse, and so on. The shortcut of Play / Stop, normally F10, stops it, and so does **Stop** on the bar that comes up after 3 seconds. The shortcuts of Pause and Stop work too, if you have set them. If it can't go on, it tells why.
- The macros that it runs and the sounds that it plays come along. Other files and programs that its steps use must be on the computer. Sounds play on the output that Windows uses.
- The keys go to the window in front, which is usually the folder where you opened the file. Begin the macro with **Activate or close a window** or **Open a file or program** if it types something.
- Steps that need a device or a connection of DeviceMacro can't be in it: mouse DPI, Launchpad, Stream Deck, headset, the Steam Controller's mouse and keyboard, OBS, Discord, and recording sound or playing the latest clip. DeviceMacro tells which ones they are.
- The file is about 32 MB, because all of DeviceMacro is in it. It does not follow later changes of the macro: compile it again.
- It is not signed, so Windows may warn on another computer: choose **More info**, then **Run anyway**. Some antivirus programs may stop it.
- Anyone who has the file can find out what the macro does and types, so do not share one that has a password in it.

## Good to know

- When the battery of a wireless mouse, keyboard or headset goes down to 20%, a small window tells it in the corner of the screen, and once more at half of that. It shows also while DeviceMacro is hidden, but not on top of a game that uses exclusive full screen. **Disable battery warning**, beside the battery on each device's page, stops it for that device.
- A game or program running as administrator only accepts macros if DeviceMacro also runs as administrator.
- Some online games ban macros. Check the rules of the game.
- Settings and the log are in `%APPDATA%\DeviceMacro`. Macro text is stored there as plain text.
- The K95 Platinum **XT** uses a different protocol and is not supported yet.

## G502 X PLUS

Works on the cable and with the LIGHTSPEED receiver. The wired G502 X and the G502 X LIGHTSPEED use the same commands and are accepted too.

- **Sensitivity** has the speeds, DPI shift and the report rate, on the cable and wireless. **Lights** has the effect, color and brightness.
- The battery's charge shows on the right, beside **Macro**, **Sensitivity** and **Lights**.
- Nothing is written to the mouse's memory until you press **Save to mouse**. The old settings are copied to `%APPDATA%\DeviceMacro\mouse-backup` first. Without saving, quitting the app, or switching the mouse off and on, gives it back its own settings.
- Until you set a button, the mouse is left as it is. After that, buttons on **Default** have their factory function, also if G HUB stored something else on the mouse.
- G9 on its default switches that mouse to the next profile while any button is set.
- The left button can be changed too, but DeviceMacro warns first, because the mouse then no longer clicks. After you accept the warning, it stays away for 10 minutes. To change it back without a left click, right-click the left button in the picture and press Enter, which chooses **Default**.
- If the app is ended by force, set buttons stay silent until you start it again or switch the mouse off and on.

## Other G502 mice, G203, G305, G402, G403, G900 and G PRO Wireless

They work like the G502 X PLUS above, with these differences:

- Their settings can't be saved in the mouse. DeviceMacro uses them while it runs.
- The turning of the wheel can be set only on the G502 X models and the G502 LIGHTSPEED.
- The two buttons on the right side of the G900 and the G PRO Wireless do what is stored in the mouse until you set them. The button under the G PRO Wireless goes to the next speed.
- Several of these gaming mice work at the same time, also two of the same model. Each has its own tab, buttons, speeds and lights, and is known again by a number of its own, whichever receiver or cable it is on. A new one starts with a copy of the first one's settings. Two of the same model that don't tell their number are told apart by the USB port, so keep those in their ports. The macro list is shared by all devices.

## Powerplay

The first Powerplay mat has a LIGHTSPEED receiver inside. The Powerplay 2 only charges, so there is nothing in it to connect to.

- A mouse that is paired with the mat works as it does with its own receiver, and has its own tab.
- **Pair a mouse** opens pairing for 30 seconds. Switch the mouse off and on close to the mat. The mat has room for one mouse, so the new one probably replaces the old one.
- **Light** has the effect, color and brightness of the mat's light, for each profile. Nothing is written to the mat's memory.

## Ordinary keys

Under **Macro** on the K95 Platinum, and under **All keys** on the older K95 RGB, SideWinder X4, G915 and the other keyboards with macro keys, any key can have a macro or be disabled: letters, Enter, Ctrl, the numpad and the media keys. Keys with something set are bright.

- DeviceMacro warns before a key loses its own work. After you accept the warning, it stays away for 10 minutes. **Default** in the key's menu brings the key back, and needs only the mouse.
- On a K95, only that keyboard's key changes. On the others the key changes on every keyboard you type with, because Windows does not tell which one a key came from.
- On the lock screen, and when Windows asks for administrator rights, the keys type as usual. A K95 needs a moment for it. They also type as usual while a macro is recorded, while a window of DeviceMacro asks for a key, and while a macro played in the Macro Recorder blocks the keyboard or mouse, so that its shortcut always stops it.
- Macros can press a key that has something set. It then works as usual.
- If the app is ended by force, the set keys of a K95 stay silent until you start the app again or unplug the keyboard and plug it back in. Other keyboards type as usual at once.
- The volume roller of the K95 can't be set.

## G915, G913 and G815

- G1 to G5, M1 to M3 and MR can be set. The keyboard gives all of them to programs or none, so when one is set, the others stop doing what is stored in the keyboard.
- The lights are not changed. Quit G HUB, because it takes the same keys.

## M705

Works with its USB receiver. There are two versions, and the app shows which buttons yours lets programs use.

- The old one (M-R0009 on the label) gives the thumb button and the sides of the wheel. Its other buttons can't be changed.
- Some of the old ones, such as those with firmware 17.01, give only the thumb button. Windows does not tell programs whether it went down or up, and says nothing if the mouse moves at that moment. So hold the mouse still while you press it. Each press is made a short one, so that nothing stays down when the release is missed. Because of that, this button can't be held down.
- The newer one (M-R0073) gives the middle, back and forward buttons and the sides of the wheel. It has no thumb button.
- Quit Logi Options and SetPoint, because they take the same buttons.

## Older K95 RGB

- G1 to G18, M1 to M3 and MR can be set. The brightness and lock keys work as on the K95 Platinum.
- The lights have an effect, a color and a brightness for each profile, but no colors for single keys. Nothing is saved in the keyboard.

## Scimitar

- The twelve side buttons and the two behind the wheel can be set. The mouse is left alone until one of them has something set.
- While one is set, DeviceMacro changes the speed when the buttons behind the wheel are pressed, with the speeds that are stored in the mouse.
- The lights are not changed. Quit iCUE, because it takes the same buttons.

## Razer Naga Epic Chroma

- The speed, the lights of the wheel and the side buttons, and the battery work on the cable and with the receiver. The mouse stores the speed and the lights. Only changes are written.
- The twelve side buttons type the number row like a keyboard, and Windows does not let a program take keys from one keyboard only. **Use the side buttons here** stores the keys F13 to F24 on them, in the mouse's memory, and DeviceMacro takes those. What they had is copied to `%APPDATA%\DeviceMacro\mouse-backup` first, and **Give the side buttons back** restores it.
- It is not known whether this mouse has the command for that. The app asks the mouse and says so if it does not. The side buttons then go on typing numbers and can't have macros.
- F13 to F24 of any other keyboard start the same macros. While DeviceMacro is not running, the side buttons type no numbers.
- Quit Razer Synapse, because it writes the buttons again.

## Razer, SteelSeries and ASUS mice

These mice can only be told to send keys. DeviceMacro gives the buttons that you set the keys F13 to F24, takes those keys from Windows and starts your macros. The left and right button stay as they are. Speeds and lights are not changed here.

- **Razer** mice keep the keys in their own memory, so nothing is written before you press **Store the buttons on the mouse**. What the buttons had is copied to `%APPDATA%\DeviceMacro\mouse-backup` first, and comes back when you set a button to Default and store again. While DeviceMacro is not running, the stored buttons do nothing. The app asks each mouse first which buttons can be changed, and says so if it has no command for it. The command has been confirmed by others only on some Razer mice, not on these models.
- **SteelSeries** mice get the keys only for as long as DeviceMacro runs, and their memory is not changed. The mouse can't tell what its buttons had, so while something is set, the other buttons have the maker's own functions instead of what you chose in SteelSeries GG. Switch the mouse off and on to get those back. The numbered buttons can be in another place than in the picture.
- **ASUS ROG Spatha X** gets the keys in its working memory too, and what it had is put back when DeviceMacro closes. It is not known whether it takes F13 to F24. The app reads them back and says so if it does not. The places in the picture are not certain.
- F13 to F24 of any other keyboard start the same macros. A button can't have a macro if a G-key that is set on a [G915 X](#g915-x), or a picked key of a [Keychron or Lemokey](#keychron-lemokey-and-gmmk-numpad), uses the same key.
- Quit Razer Synapse, SteelSeries GG or Armoury Crate, because they write the buttons again.

## G27

The wheel, the shifter and the pedals each have a picture. Press a button on the real wheel, and it is chosen in the app.

- The buttons, paddles, gears, D-pad and pedals can be set. A pedal starts its macro half way down, until you choose another point.
- Without Logitech's software the wheel starts in a simple mode, where the shifter and the clutch do nothing. **Turn on the shifter and clutch** changes that, and the app then does it every time the wheel is connected. Nothing is stored in the wheel.
- By default each button and pedal is itself: games see the wheel's own button, and DeviceMacro adds nothing. **Default** in the menu brings that back. Games go on seeing the button also when it has a macro, because hiding it would need a driver.
- Under every picture, a small wheel turns with yours, and a bar for each pedal rises as you press it. The line on a bar is where the pedal's macro starts. Drag the red knob beside the bar to move it between 5% and 95%. Each profile has its own points.
- Games that know the wheel read the pedals from it themselves, each with its own depth. That needs no driver from Logitech, but the clutch works only when the shifter and clutch are turned on.
- For other games, the menu of a pedal has **Game controller**: the pedal then moves a trigger or a stick of the [controller that macros press](#game-controllers), as deep as you press it. R2 is usually the throttle and L2 the brake. Choose a stick for the clutch. This needs the ViGEmBus driver. A game that also reads the wheel gets the pedal twice, so set only one of them in the game.
- **Force** has these settings for each profile. The wheel keeps its own until you change one of them.
  - Overall strength: makes all of the forces weaker together.
  - Stiffness: how heavy the wheel is to turn.
  - Damping strength: resistance that grows with the speed of turning.
  - Centering strength: how hard the wheel turns back to the middle.
  - Play: how many degrees the wheel turns loosely in the middle before the forces start, both sides together.
  - Degrees of rotation: from 40 to 900 degrees from end to end.
- The forces need the shifter and clutch turned on. They are the same in every game, and nothing is stored in the wheel. Quitting the app gives the wheel its own spring and 900 degrees back.
- The strength of a game's own effects, combined pedals and the sensitivity of the pedals are settings of Logitech's driver, so they are not here. If Logitech Gaming Software is running, it and DeviceMacro can change each other's forces.

## K100, K55 RGB PRO and Vanguard Air 99

- The six G-keys or S-keys can be set, on the Vanguard also the Stream Deck key, and on the K100 and the Vanguard the dial: turning left, turning right and pressing.
- All lights have one color: Static, Breathing, Color cycle or Off, with a brightness. Single keys have no colors of their own.
- While DeviceMacro runs, the keyboard does not use the lights and macros that are stored in it. The dial of the Vanguard changes the volume until you set something else, and the dial of the K100 does nothing. Quitting the app gives the keyboard back to its own settings, and nothing is stored in it.
- If an ordinary key stops typing, press **Disable** at the top right and tell which key it was. The extra keys of European Vanguards are the least certain.
- Quit iCUE, because it uses the same commands.

The **Galleon 100 SD** has no G-keys. Its twelve display keys, two dials and big display work as a [Stream Deck](#stream-deck), and the rest is an ordinary keyboard. Quit iCUE and the Stream Deck app.

## G915 X

- G1 to G9 can be set on the G915 X and G915 X LIGHTSPEED, with a cable or a receiver, not over Bluetooth. The G913 X and G815 X are recognized by their names.
- These G-keys type F13 to F21 by themselves, and DeviceMacro takes those. Nothing is sent to the keyboard. F13 to F21 of any other keyboard start the same macros. A G-key with nothing set goes on typing its own key.

## BlackWidow V4 Pro

- M1 to M5, the three side buttons and pressing the dial can be set. The lights are not changed.
- While one of them is set, the keyboard is in the mode that Razer Synapse uses: its Fn combinations do not work, and the dial may scroll instead of changing the volume. With nothing set, the keyboard is left alone. Quitting the app ends the mode.
- Quit Razer Synapse, because it uses the same keys.

## Keychron, Lemokey and GMMK Numpad

These have no macro keys of their own, so you pick up to twelve keys that start macros.

- Click a place in the picture, press **Choose the key**, and then press the key on the keyboard. The keyboard stores a hidden key from F13 to F24 on it, in its own memory, and DeviceMacro takes that. Only this keyboard changes.
- What the key had is copied to `%APPDATA%\DeviceMacro\keyboard-backup\via` first, and **Give back** restores it. Nothing is written before you choose a key.
- A picked key with nothing set types what it always has. While DeviceMacro is not running, picked keys do not type, so give them back before you remove the app.
- A key that does two things in the keyboard, such as a different thing when it is held, can't be picked.
- It works with a cable, and also with the receiver if the receiver lets VIA through. Bluetooth does not work.
- Models without VIA, such as the first K and C series, can't be used this way. A GMMK Numpad with its first firmware can't either.
- F13 to F24 are shared with the side buttons of a [Naga](#razer-naga-epic-chroma), the [mice whose buttons send keys](#razer-steelseries-and-asus-mice) and the G-keys of a [G915 X](#g915-x). The app does not let you choose a key for a place that one of them uses.
## Other wheels and flight sticks

The wheels, shifters and flight sticks of the [list](SUPPORTED-DEVICES.md) share a kind of tab. Their buttons are in a plain box by their numbers, with a name when it is known, and the D-pad and the pedals have a page of their own. Press a button on the device, and it is chosen in the app.

- A pedal starts its macro half way down. Steering, sticks and levers can't start macros.
- By default each button is itself, and games go on seeing it also when it has a macro.
- DeviceMacro only listens to these devices. It never sends them anything, so their forces, lights and screens stay with the maker's own software.
- **Logitech G920 and G923** start in a console mode, and G HUB switches them to the PC mode that DeviceMacro reads. Set the switch of a G29 to PS3.
- **Thrustmaster** wheels must be in their PC mode, not PlayStation or Xbox. The TH8S needs a USB cable of its own. The pedals of the T98 are left out, because it is not known how it tells about them.
- **Sol-R** sticks and throttles are also known by the name that they tell.
- A **Moza R5** has room for 128 buttons, and which of them do something depends on the rim.
- If a name is on the wrong button, go by the number. `log.txt` tells what the device has.

## SideWinder X4

- S1 to S6, the bank key and the record key can be set. Its lights are not changed.
- Quit Microsoft Mouse and Keyboard Center if it is running, because it uses the same keys.

## MX Master

Works over Bluetooth and with a Logi Bolt or Unifying receiver. The cable only charges the mouse.

- The haptic panel is only on the MX Master 4. On the 2S and the original, the thumb wheel can't be set.
- Every button can be set except left and right click, which the mouse does not let programs change. The haptic panel, the gesture button, the wheel mode button and both directions of both wheels can be set too.
- A button that has nothing set stays with the mouse and works as before. The haptic panel does nothing by itself without Logi Options+.
- **Sensitivity** has these settings for each profile. Anything you do not change stays as the mouse has it, and a setting that your mouse does not have is not shown.
  - Scroll wheel: direction, force of the notches, smooth scrolling and SmartShift.
  - Thumb wheel: speed and direction.
  - Button press sensitivity of the haptic panel.
  - Pointer speed, from 200 DPI to the highest that the mouse has.
- With smooth scrolling, or a thumb wheel speed other than 50, the app does the scrolling. It then does not scroll windows that run as administrator, unless DeviceMacro does too.
- Nothing is written to the mouse's memory. Quitting the app, or switching the mouse off and on, gives it back its own settings.
- If the app is ended by force, set buttons stay silent until you start it again or switch the mouse off and on.
- Quit Logi Options+, because it takes the same buttons.

## Arctis Nova Pro Wireless

Works through the base station on its USB cable. Quit SteelSeries GG first, or disable the headset here while you use GG.

- The charge of the battery in the headset and of the spare one in the base station shows on the right, in steps of an eighth.
- **Noise control** has noise cancelling, transparency and off. It follows the button on the headset.
- The equalizer, the microphone's volume, your own voice in the headset, turning off by itself and the brightness of the microphone's light belong to the profile. **Leave as it is** sends nothing.
- The **Headset** steps of a macro change the noise control, equalizer, your own voice or the microphone's volume, to one value or to the next one each time.
- The app does not tell the headset to store anything. Quitting or disabling does not bring back the earlier settings.
- The wheel and the screen of the base station are not used yet. Sonar's sound effects are part of SteelSeries GG.

## Launchpad

Works with the Launchpad Mini MK3, X, Pro MK3, MK2, Pro, and the original Launchpad, Mini and S (these show only red, green and mixes of the two).

- Click a pad to choose what it does. On the right, give it a label, a color and a light: static, pulse, blink, rainbow, ripple or off.
- Each profile has up to 16 pages. The "Go to page" step of a macro opens one.
- Drop a sound file on a pad, and the pad plays it. If the pad does something already, you are asked first. More files at once go to the next free pads.
- Drag a pad onto another to swap them. Ctrl+C, Ctrl+X, Ctrl+V, Delete and Ctrl+Z work on the chosen pad.
- A pad turns white while its macro runs, and pressing it again stops the macro.
- "Change pad color" in a macro gives its pad another look, or its own look back when it has that one already.
- **Stealth** turns all lights off while the pads keep working. 
- To color many pads at once, draw a box over them with the mouse, starting beside the pads or on a grey pad. Hold Ctrl or Shift to start anywhere, or to add pads by clicking. Choosing a color or light changes only that; macros, sounds and labels stay. **Macro** gives all of them the same macro. **Delete** empties all chosen pads, and Ctrl+Z brings them back.
- **Brightness of all lights**, under a pad's light, dims the whole Launchpad on every page and in every profile.
- **Launchpad settings** has the audio devices. "Play sound" steps are heard on the audio output, and on a second one if you choose it. An audio input, such as a microphone,
  is heard on the second output together with the sounds. With a virtual audio cable there, others in a call hear both.
- **Save to Launchpad** stores the open page in the memory of a Launchpad Mini MK3 (in **Drums**, **Keys** or **User**) or Launchpad X (in **Custom 1** to **4**), and those pads then work without DeviceMacro. See [below](#pads-in-the-launchpads-memory).
- **Export** in **Launchpad settings** saves the pads of all profiles and their macros to a file, and **Import** brings them in again.
- **Import from Launchpad Macro** shows when that app has pads on this computer. It brings in the profiles, pages and pads of [Launchpad Macro](https://github.com/D1abetus/LaunchpadMacro), and changes nothing there. If the current profile has no pads,
  the open Launchpad Macro profile goes there. The others become new profiles with the current keyboard and mouse settings.
- Don't run both apps at once.

### Pads in the Launchpad's memory

Only pads with one of these functions are saved. The others stay dark there, and the window tells which ones and why.

- **A key or a shortcut:** one key, with or without Ctrl, Shift and Alt. The Windows key can't be saved.
- **MIDI** in a pad's menu, for music programs: a note, a control change (CC), a program change, or a fader that takes the whole row or column of the pad. All faders of a page must go the same way. These do nothing while DeviceMacro uses the Launchpad.
- Each pad's color, as the nearest of the 128 colors that the memory has and without effects, and one color for all pressed pads.

Macros, sounds, media buttons and the round buttons can't be saved.

The saved pads work while DeviceMacro is closed or the Launchpad is disabled in it: press **Drums**, **Keys** or **User** on the Launchpad. Saving replaces everything in the chosen place. What was there is first copied to `%APPDATA%\DeviceMacro\launchpad-backup`, and **Put back the old one** in the same window returns it. If the Launchpad does not tell what it had, nothing is replaced before you say so.
Novation has not published how this memory works. The format comes from [lpx64](https://github.com/benvantende/lpx64) and [ncc](https://github.com/taylordotfish/ncc), and saving has not been tried on a real Launchpad yet.

## Stream Deck

Made for the Stream Deck (all versions with 15 keys), Mini, XL, Neo, +, + XL, Studio and Pedal. Many can be used at once, each with [settings of its own](#many-devices-at-once).

- Click a key to choose what it does. On the right, give it a text, a color and a picture. Without a text, the key shows what it does. A key is black until you choose a color.
- Each profile has up to 32 pages. **Pages** in the menu of a key has **Next page**, **Previous page** and **Go to page**, and macros have the same steps.
- **Page indicator**, also in **Pages**, makes the key show the number and name of the open page. Pressing it does nothing.
- **CPU, GPU and RAM** in the menu of a key shows how busy that part of the computer is, once a second, as in the Task Manager. The temperature of the graphics card is there too. That of the processor is not, because it needs a driver.
- **Stealth** turns all displays and lights off while the keys keep working. It is a button in the window, a choice in the menu of a key and a step of a macro.
- **Clock, timer and counter** in the menu of a key makes it one of these. A text of your own goes below the time or the number.
  - **Stopwatch** starts and stops with a press, and **Counter** goes up by one. Hold the key down for a moment to go back to 0.
  - **Timer** starts and stops with a press, and its time is set on the right. When it is up, the key blinks and Windows plays a sound. Hold the key down to start over.
  - They keep what they have reached when the app is closed, and a running stopwatch goes on.
  - **Clock** shows the time, the time with seconds, or the time and date, in the format of your Windows settings.
- Drop a picture on a key, or drag a key onto another to swap them. Ctrl+C, Ctrl+X, Ctrl+V, Delete and Ctrl+Z work on the chosen key.
- A key has a white edge while its macro runs, and pressing it again stops the macro.
- Dials have three places: turning left, pressing and turning right. The touch strip above them works as one key for each dial, and swiping it changes the page.
- On the Neo, the two touch keys change the page until you choose something else for them, and the small display shows the page's name.
- Pictures are copied to `%APPDATA%\DeviceMacro\key-images`. GIFs and animated WebP pictures move on the key. One of more than 2048 x 2048 pixels or 30 MB stands still.
- Elgato's own app must not run at the same time. Its profiles and plugins are not brought in.

## Game controllers

**Your own controller starts macros.** Its tab has a picture of it, and every button, arrow and trigger can have a macro.

- Xbox, PlayStation 4 and 5 and Switch Pro controllers work on the cable and over Bluetooth, and so do most others that Windows takes for an Xbox controller. Many can be used at once, each with [macros of its own](#many-devices-at-once).
- The names are the ones of PlayStation and Xbox. A Switch Pro controller goes by the place of the button, so its B is Cross / A. The same goes for 8BitDo controllers with Nintendo's names.
- 8BitDo controllers work in their X and D modes, and the S mode shows them as a Switch Pro controller. In the D mode their back buttons have macros of their own. In the X mode, and on the Razer, GameSir, Nacon and Turtle Beach controllers, Windows does not tell about the back buttons: they press what the controller itself has been set to press.
- A GameSir T4n Pro Super Nova works with a cable or its receiver, not over Bluetooth.
- A button that you have not changed works as itself: B is B and Y is Y. **Default** in its menu brings that back.
- Games go on seeing the buttons of these controllers also when they have a macro, because hiding them would need a driver. The sticks can't start macros.
- Games don't see a Steam Controller without Steam. DeviceMacro passes its buttons, sticks and triggers on to them, except the buttons that you have given something else to do. This needs the driver that is told about below. Without it, those buttons do nothing in games, but macros work. On the first Steam Controller the right pad is the right stick. When you play through Steam, switch **Let games see the Steam Controller as a game controller** off on its page, or games get every press twice.
- The first Steam Controller (2015) has its own picture, with its two round pads, one stick and grips. Its left pad works as arrows.
- **Back and pads** has the buttons that only some controllers have: the back buttons of the Steam Controllers, the DualSense Edge and 8BitDo controllers, the C buttons of the 8BitDo 64, and the quick access button and pressed pads of the Steam Controllers.
- Without Steam, a Steam Controller works as a mouse and keyboard, so its buttons also click and type. A choice on its page stops that while DeviceMacro uses it. A button of any device can turn the same choice on and off while you play (**Steam Controller** in its menu), and so can a step of a macro (**Game controller**). Steam can change the same setting, so close Steam if the choice does not hold.

**Macros can press a controller.** In the Macro Recorder, **Game controller** has steps for the buttons, such as Circle, Cross, R1 and R2, and for the sticks. Games on this computer see a controller of their own. It does not reach a console.

- Windows needs the free [ViGEmBus](https://github.com/nefarius/ViGEmBus/releases/latest) driver for this. **Settings > Connections** on the home page has a button for getting it. Its maker ended the work on it in 2023, so it gets no fixes. Everything else works without it.
- Games see a PlayStation 4 controller, or an Xbox 360 one if you choose that in the same place. If a game does not react to one, try the other.
- The controller connects when a macro first needs it, or when a Steam Controller is connected, and stays until DeviceMacro closes. The first press waits a moment for that. If a game looks for controllers only when it starts, press **Connect** before you start it.
- Some online games ban controllers that are not real, and some anti-cheat programs notice the driver.

## OBS and Discord

The menu of every button has **OBS** and **Discord**, and macros have the same steps. In a macro you can also choose on or off instead of the other way than now.

- **OBS:** switch the scene, mute a sound, show or hide a source, the stream, the recording and its pause, the replay buffer and the virtual camera.
  In OBS 28 or newer, switch on **Enable WebSocket server** under **Tools > WebSocket Server Settings**. Then press **Get from OBS** in **Settings > Connections** on the home page. OBS must be on the same computer.
- **Discord:** mute the microphone, deafen, push to talk, and leave the call. Discord lets programs do this only through an application of your own, which is free and made once. **Settings > Connections** shows the steps.
- Discord takes the changes back when DeviceMacro quits. While DeviceMacro is connected, other programs may not be able to change the same settings.
- The OBS password, the client secret and Discord's permission are in `%APPDATA%\DeviceMacro\connections.dat`, which only your Windows user on this computer can read. They are not in the settings file.
- Without the connection, a **Shortcut** step can mute and start things too, if you choose that shortcut in the Keybinds settings of Discord or the Hotkeys of OBS.

## VoiceMacro

Say a word, and its macro runs. Speech is recognized on your computer and is not sent anywhere.

- Press **Add word**, write the word and choose what it does. Forms that mean the same go together with a comma, such as `jump, jumping`.
- Press **Listen**, or F7 also inside a game. The first start downloads the speech model (490 MB, 650 MB on disk) from GitHub. If the separate VoiceMacro app has it already, that one is used. The words are recognized on your computer, and the usage statistics of the speech library are turned off.
- **Play sounds on** is where the sounds of macros are heard. SoundMacro and the Launchpad's settings have the same setting.
- English and Finnish have been tried most. **Accuracy** sets how exact the match must be, and **Cooldown** how soon the word can run its macro again.
- The words of the separate VoiceMacro app can be brought in with one button, which shows when they are on this computer.

## ClipMacro

Records, edits and converts sound clips. Everything happens on this computer.

- **Record** records the chosen microphone, or what an output plays, for up to an hour. It goes on while another window is in front. A device's button or a macro can start and stop it too, see [Recording clips](#recording-clips). **Audio settings** has the input, mono or stereo, the sample rate, the length, the format and the folder. The recording is saved there while it goes on, and stays as it is until you press Save.
- The menus at the top have everything. The buttons below them have what is used most.
- **File > Open** (Ctrl+O) opens WAV, MP3, FLAC, OGG, M4A, AAC and WMA files, and takes the sound out of videos: MP4, M4V, MOV, MKV, WEBM, AVI and WMV. Windows reads them, so a rare kind of video may not open. The video is not changed.
- Or drag a file here from a folder. When a sound is open already, the file is added to it at the place where you drop it, and what comes after moves later. Several files go one after another.
- **Close** in the top right corner (Ctrl+W) closes the sound that is open. If it has changes that are not saved, it asks whether to save them. Undo brings the sound back.
- **File > New window** (Ctrl+N) opens another ClipMacro with a sound of its own, as many as you want. What you copy or cut in one can be pasted in the others.
- **File > Metadata** changes the title, artist, album, track, year, genre and comment that are saved in the file. If the sound has not been changed, only these are written, so an MP3 file loses no quality. Converting keeps them, and a cover picture too, except that WAV shows it only in some programs.
- Drag over the curve to select a part. Ctrl and the mouse wheel zoom, and the wheel alone moves sideways. Shift and a click moves an end of the selection. The times at the bottom can also be written.
- **Labels**: **Edit > Add label** (Ctrl+B) puts a text or a comment at the cursor or over the selection. They show below the curve and move along when the sound is edited. A click selects their place, and a double click changes or deletes one. They are saved beside the sound in a text file that Audacity can open too.
- **View > Show clipping** shows in red where the sound is too loud and breaks up. It can be turned off.
- **Play** plays everything from the start, and **Selection** only what is selected. **Space** plays the selection, or from the cursor when nothing is selected, and pauses. The next Space goes on from the same place. Only you hear it: the second output, which others in a call may hear, is left out. **ClipMacro plays on** in the audio settings chooses another output for it.
- **Cut** (Ctrl+X), **Copy** (Ctrl+C), **Paste** (Ctrl+V) and **Delete** work also from one sound to another. **Keep only selection** takes the rest away. **Undo** is Ctrl+Z and **Redo** Ctrl+Y.
- **Add silence** puts as many seconds of silence as you want before the start, after the end or at the cursor.
- The tools in the **Effect** menu change the selection, or everything when nothing is selected:
  - **Fade in** and **Fade out**. Without a selection they are one second long.
  - **Volume boost** makes a quiet clip louder without breaking it up. **Auto normalize** sets a clip to a good loudness by itself (-14 LUFS, as in music services), so clips done with it sound equally loud. **Normalize** makes it as loud as it goes, and **Change volume** changes it by a number.
  - **Bass boost** and **Equalizer**, with five bands and ready-made choices.
  - **Reduce noise** takes away steady noise such as a fan, hum or hiss. If the quietest moments are not only noise, select a spot that is and use it as the sample.
  - **Remove hum** takes away the low hum of the mains (50 or 60 Hz and its multiples). It finds the frequency by itself and hardly touches anything else.
  - **Remove reverb** makes the echo of a room quieter. It works best on speech, and it does not take all of the echo away.
  - **Remove breaths** makes the breaths between the words as quiet as the room. The length stays the same.
  - **Remove silence** shortens the silent parts that are longer than you choose.
  - **Remove clicks and crackle** takes away clicks and pops, and crackle such as on an old record.
- **Effect > Separate vocals** takes the singing out of a song. Keep the vocals or the background, or save both as files. The first time it downloads a network of 67 MB from GitHub, and after that it works without the internet. The song is not sent anywhere. A whole song can take a few minutes, and **Stop** ends it. Some of the music can still be heard in the vocals.
- The **Envelope tool** (F2) changes the volume over time. Click the curve to make points, and drag them up for louder, at most +6 dB, or down to silence. A right click takes a point away, and **Clear envelope** all of them. The points can be moved until you make another edit. The **Selection tool** (F1) goes back to selecting.
- The sound is in a box that shows where it starts and ends. With the **Stretch tool** (F3), drag the end of the box: longer makes the sound slower, shorter makes it faster. **Effect > Change speed** does it with a number, also for only the selection. The pitch stays the same, unless **Keep the pitch** is turned off there.
- **File > Save** (Ctrl+S) saves over the open file, and **Export as** makes a new WAV, MP3, M4A or FLAC file. **Convert files to** does the same for many sounds or videos of any length at once, beside the originals, and replaces nothing.
- **Make a macro** makes a macro that plays the clip. Choose it for any button.
- One channel can be 60 minutes and two channels 30 minutes long.
- Edits that are not saved are lost when DeviceMacro quits.

### Recording clips

**Record sound** is in the menu of every button and among the steps of macros, under **ClipMacro**. The first press starts recording, and the next one stops and saves the clip as a WAV or MP3 file. A clip can also end by itself after a time that you set, such as 10 seconds. In the menu of a button, **Start recording sound** and **Stop recording sound** do only the one, for two buttons.

In a macro, **ClipMacro > Record sound** has all of this in one step:

- **Start / Stop**, **Start / Pause**, **Start** or **Stop**. A paused recording goes on in the same file. **Start** goes on with a paused one too, and **Stop** also ends a paused one.
- **Record from** chooses the device: a microphone, or what an output plays. Many devices can be recorded at the same time, each with a step of its own. **Stop** ends the recording of one device, or every recording that is running.
- **Open ClipMacro** opens the finished recording in a new ClipMacro window, so you can start another one while the earlier ones stay open.
- **Save** saves it ready in the folder that you choose, as WAV, MP3, M4A or FLAC. Before that it can normalize it and remove hum, breaths, silence, and clicks and crackles. If the file can't be made, the recording stays as a WAV file in the folder of the clips.

A clip that a button records is open in ClipMacro when you go there, ready to be edited, unless a sound with unsaved edits is open. While it is recorded, a sound that is open in ClipMacro stays in sight.

- **Audio settings** in ClipMacro, and **Settings > Sounds** on the home page, choose what is recorded: the same device as the audio input, another microphone, or what an output plays. Mono or stereo, the quality (sample rate, 16000 to 96000 Hz), the length, the file format and the save location of the clips are there too. Without a choice it is `DeviceMacro clips` in your Music folder.
- **Play the latest clip**, in the same places, plays the newest clip in that folder on the outputs that other sounds use.
- **Sound activated** records only while it is louder than the level you set, from -60 to 0 dB, and leaves the quiet moments out. A little is kept before and after each sound, so that words are not cut. A set length counts only what is recorded.
- **Stop all macros** and quitting DeviceMacro also stop the recording and save it. A clip can be one hour long.

## SoundMacro

Record a sound, and its macro runs when the sound plays again.

- Listen to everything a device plays, to a microphone, or to one window only (Windows 10 version 2004 or newer).
- Press **Record**, and ClipMacro opens. Record the sound there with **Record** and **Stop**, cut and edit it, and press **Done, to SoundMacro**. It records what SoundMacro listens to. You can also add a sound file. Silence at both ends is cut off, and 3 seconds are kept.
- Press **Listen**, or F8 also inside a game. The monitor shows how well each sound matches, and the dashed line is the **Accuracy** it must reach.
- To bring in the sounds of the separate SoundMacro app, press **Bring them in** and choose its `SoundMacro.exe`.

Good to know about both:

- Words and sounds belong to the profile. Their macros are in the same list as those of the devices.
- One macro runs at a time for the words, and one for the sounds. **Test mode** shows hits without running anything.
- While a profile has words or sounds, its shortcut does not reach other programs. Press **Shortcut** on the page to use other keys. To free the key, clear **F7 starts and stops** or **F8 starts and stops** in **Settings > Shortcuts** on the home page.
- Close the separate VoiceMacro and SoundMacro apps, so that macros don't run twice.

## Backup

**Settings > Backup** on the home page saves everything to one zip file, and restores it on this or another computer.

- The file has the macros, profiles, buttons, lights, pads, words, recorded sounds, key pictures and settings, and the sound files that macros play. What is stored in a device's own memory and the speech model are not in it. The OBS password and the permission from Discord are not either, so connect them again on another computer.
- Restoring replaces everything and restarts the app. What you had before is first kept in `%APPDATA%\DeviceMacro\backups`, and can be restored the same way.
- Recorded clips are your own files and are not in the file. If the folder chosen for them is not on the computer where you restore, clips go to **DeviceMacro clips** in your music.
- Programs that macros open are not in the file, so on another computer they must be installed in the same place.
- To share only some macros, check them in the Macro Recorder and press **Export**. The macros that they run go with them. **Import** adds macros from such a file, or from a backup, and replaces nothing.
- The file is plain text inside, also for passwords that macros type. Only open files you trust, because macros can open programs, run PowerShell commands and type.
- A file from a newer version is refused until you update the app.

## Lights in the keyboard's memory

Under **Lights**, press **Save to keyboard** and choose a keyboard profile. The app writes there only when you do this.

- Only lights are saved. Macros need the app running.
- The memory holds 5 colors besides black. Rainbow wave uses the keyboard's own version at full brightness.
- The keyboard can't change lights alone, so the app clears the profile and writes all of it again. Macros already stored there are kept.
- If the profile holds anything the app does not know, it stops before changing it.
- The first save copies the old profile to `%APPDATA%\DeviceMacro\keyboard-backup`. **Old lights** puts its lights back.
- The saved lights are read back and compared. If saving is cut off, that profile can stay empty until you save again.
- iCUE keeps its own copy of each profile there, so it would still show the old lights.
- This works only with firmware 3.29, the version these commands are known on.

## If the lights or G-keys stop

Press **Reconnect** at the top. **Stop all macros**, on the profile row of the devices, SoundMacro and VoiceMacro, ends every running macro and lets go of its keys. A shortcut for it can be chosen in the Macro Recorder: open a macro, then **Settings > Shortcuts**, or on the home page in **Settings > Shortcuts**.

## Updates

The app checks this repository's releases each time you open it, and when you press **Check for updates** on the home page.
It downloads nothing until you press **Update now**. It then checks the file's SHA-256 checksum, puts it in place and restarts.

To publish a version, raise `<Version>` in `src/DeviceMacro.App/DeviceMacro.App.csproj` on `main`.
GitHub then tests, builds and releases it.

## Build

Needs the .NET 10 SDK, and [Inno Setup 6](https://jrsoftware.org/isinfo.php) for the installer.

    dotnet test tests/DeviceMacro.Tests
    dotnet publish src/DeviceMacro.App -c Release -r win-x64 -o publish
    ISCC /DAppVersion=1.2.3 installer\DeviceMacro.iss

`DeviceMacro.Core` holds macros, lighting, profiles and the keyboard protocol, and has no Windows code.
`DeviceMacro.App` holds the window, USB access and Windows input.
A new device needs its own finder and link (such as `IMouseFinder`, `IHidppLink`, `ILaunchpadFinder`, `ILaunchpadLink` or `IDeckFinder`, `IDeckLink`), a session (`IDeviceSession`) that plays its `DeviceSetup`, and a `DevicePage` for its tab.
Settings of older versions are converted when they are first read, and the old file is kept as `settings.json.before-0.12`.

Mouse protocol knowledge (HID++ 2.0) comes from the [Solaar](https://github.com/pwr-Solaar/Solaar), [libratbag](https://github.com/libratbag/libratbag) and [hidpp](https://github.com/cvuchener/hidpp) projects, and for the MX Master 4 also from [OpenLogi](https://github.com/AprilNea/OpenLogi). The places of the buttons on the G900 and G PRO Wireless come from [Piper](https://github.com/libratbag/piper), the G-keys of the G915 also from [these notes](https://gist.github.com/myaiexp/ce62498e0d702f2a3b289be58218822c), and the buttons of the old M705 from the Linux kernel. The force commands of the G27 come from [new-lg4ff](https://github.com/berarma/new-lg4ff). The order of the G27's axes and buttons comes from [ps5-wheel-adapter](https://github.com/Meudo31/ps5-wheel-adapter). The other commands of the G27 and the keys of the SideWinder X4 come from the Linux kernel too. The keys of the G915 X come from the OpenGHub-g915-910 project. The reports of the SideWinder X4 come from [sidewinderd](https://github.com/tolga9009/sidewinderd). The commands of the SteelSeries mice come from [rivalcfg](https://github.com/flozz/rivalcfg), those of the ROG Spatha X from libratbag, and the buttons of the Razer mice from [openrazer-win](https://pypi.org/project/openrazer-win/). The commands of the Naga come from [OpenRazer](https://openrazer.github.io) and [OpenMouse](https://www.npmjs.com/package/@openmouse/protocol); only facts were used, no code. The numbers and buttons of the game controllers from other makers, and of the wheels and flight sticks, come from [SDL](https://github.com/libsdl-org/SDL), [SDL_GameControllerDB](https://github.com/mdqinc/SDL_GameControllerDB), the Linux kernel, [these notes about wheels](https://docs.librecorsa.org/porting/wheel-hardware/), [hid-tmff2](https://github.com/Kimplul/hid-tmff2) and [Oversteer](https://github.com/berarma/oversteer).
Headset protocol knowledge comes from [HeadsetControl](https://github.com/Sapd/HeadsetControl), [nova-chatmix-linux](https://github.com/Dymstro/nova-chatmix-linux) and [OpenChatMix](https://github.com/Omjihn/OpenChatMix).
Stream Deck protocol knowledge comes from [Elgato](https://docs.elgato.com/streamdeck/hid/) and the [python-elgato-streamdeck](https://github.com/abcminiuser/python-elgato-streamdeck) project, and for the Galleon 100 SD from [node-elgato-stream-deck](https://github.com/Julusian/node-elgato-stream-deck).
Recognizing sounds comes from SoundClicker by remon2208, and speech uses NVIDIA's Parakeet and Silero VAD with ONNX Runtime. Separating vocals uses the UVR-MDX-NET-Voc_FT model of [Ultimate Vocal Remover](https://github.com/Anjok07/ultimatevocalremovergui) by Anjok07 and its developers. Objects are recognized with the YOLOX-m network of [YOLOX](https://github.com/Megvii-BaseDetection/YOLOX) by Megvii. Barcodes and QR codes are read with [ZXing-C++](https://github.com/zxing-cpp/zxing-cpp). Licenses are in [THIRD-PARTY.txt](THIRD-PARTY.txt).
Sounds are played with [NAudio](https://github.com/naudio/NAudio).
The K100, K55 RGB PRO and Vanguard Air 99 are known from [OpenLinkHub](https://github.com/jurkovic-nikola/OpenLinkHub) and ckb-next, the macro keys of the BlackWidow from [openrazer-win](https://pypi.org/project/openrazer-win/), and the keyboards of Keychron from [VIA](https://www.caniusevia.com/docs/specification) and QMK. Only facts were used, no code.
Keyboard protocol knowledge comes from the reverse engineering done by the ckb-next, OpenRGB and [corsair-protocol](https://github.com/davidedg/corsair-protocol) projects.
