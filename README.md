<div align="center">

<img src="docs/images/logo.png" alt="" width="96">

# DeviceMacro

**Macros for your keyboard, mouse, Stream Deck, Launchpad and game controller, in one Windows app.**

[![Latest version](https://img.shields.io/github/v/release/D1abetus/DeviceMacro?label=version)](https://github.com/D1abetus/DeviceMacro/releases/latest)
[![Build](https://github.com/D1abetus/DeviceMacro/actions/workflows/build.yml/badge.svg?branch=main)](https://github.com/D1abetus/DeviceMacro/actions/workflows/build.yml)

**[Download for Windows](https://github.com/D1abetus/DeviceMacro/releases/latest/download/DeviceMacro-Setup.exe)** · [Supported devices](SUPPORTED-DEVICES.md) · [Features](#features) · [Help](#help)

</div>

![The home page of DeviceMacro with device cards, app cards and the button that stops all macros](docs/images/home.png)

- **One app for all your devices.** It replaces iCUE, Razer Synapse, G HUB, Logi Options+, the Stream Deck app and SteelSeries GG for what it supports.
- **No drivers.** It uses the USB and MIDI support built into Windows. Only macros that press a [game controller](FEATURES-DEVICEMACRO.md#macros-press-a-controller) need a driver, which you install yourself.
- **Works on your computer.** Speech, sounds, texts and objects on the screen are recognized there and are not sent anywhere.

## Features

| Part | What it does |
| --- | --- |
| **[DeviceMacro](FEATURES-DEVICEMACRO.md)** | Sets what the buttons of your devices do, with lights, speeds, and profiles that change by the program in front. Controls OBS and Discord too. |
| **[Macro Recorder](FEATURES-MACRO-RECORDER.md)** | Records and plays macros, or builds them step by step: from keys and clicks to finding images and texts on the screen. |
| **[MacroPad](FEATURES-MACROPAD.md)** | Puts buttons of your own on the screen, one by one or as a grid, on top of other windows. |
| **[SoundMacro](#soundmacro)** | Runs a macro when it hears a sound that you have recorded. |
| **[VoiceMacro](#voicemacro)** | Runs a macro when you say a word. |
| **[ClipMacro](FEATURES-CLIPMACRO.md)** | Records, edits and converts sound clips. |
| **[ImageMacro](FEATURES-IMAGEMACRO.md)** | Edits images and screenshots, makes GIFs, and makes and reads QR codes and barcodes. |
| **[VideoMacro](FEATURES-VIDEOMACRO.md)** | Records the screen, and cuts and joins videos, with captions, texts, images, music and transitions. |

The links open lists that tell every function and what it does.

<table>
  <tr>
    <td width="50%"><img src="docs/images/mouse.png" alt="The buttons of a mouse and what each does"><br><b>DeviceMacro:</b> click a button and choose what it does</td>
    <td width="50%"><img src="docs/images/stream-deck.png" alt="The keys of a Stream Deck with their colors and pictures"><br><b>Stream Deck:</b> macros, pictures and clocks on the keys</td>
  </tr>
  <tr>
    <td><img src="docs/images/macro-recorder.png" alt="A macro with two branches side by side"><br><b>Macro Recorder:</b> steps, and branches that play at the same time</td>
    <td><img src="docs/images/imagemacro.png" alt="An image open in ImageMacro with the curves tool"><br><b>ImageMacro:</b> layers, screenshots and QR codes</td>
  </tr>
  <tr>
    <td><img src="docs/images/macropad.png" alt="A grid of buttons in MacroPad and the settings of one key"><br><b>MacroPad:</b> buttons of your own on the screen</td>
    <td><img src="docs/images/videomacro.png" alt="A video open in VideoMacro with its tracks below"><br><b>VideoMacro:</b> cut and join videos</td>
  </tr>
</table>

## Supported devices

Keyboards, mice, keypads, dials, pedals, game controllers, wheels, flight sticks, Launchpads, Stream Decks and a headset, from Corsair, Logitech, Razer, SteelSeries, Elgato, Novation and others.

See the **[list of supported devices](SUPPORTED-DEVICES.md)** for the exact models, and for which ones have been tried on a real device.

> [!NOTE]
> The K95 Platinum **XT** uses a different protocol and is not supported yet.

## Install

1. **Quit other software that uses the devices**, such as iCUE, Razer Synapse, G HUB, Logi Options+, the Stream Deck app, Launchpad Macro or Ableton Live.
2. **Download [DeviceMacro-Setup.exe](https://github.com/D1abetus/DeviceMacro/releases/latest/download/DeviceMacro-Setup.exe)** and run it. It is installed for your user only and needs no administrator rights.
3. **Open DeviceMacro** from the Start menu.

> [!IMPORTANT]
> The file is not signed, so Windows may warn about it. Choose **More info**, then **Run anyway**.

Don't want an installer? `DeviceMacro.exe` in the [releases](https://github.com/D1abetus/DeviceMacro/releases/latest) is the same program. Both use the same settings.

## First steps

1. **Pick a device.** Open **DeviceMacro** on the left edge. Each connected device that is supported has its own tab at the top, and its dot is green when it works. Drag the tabs to put them in the order you like.
2. **Click a button** in the picture of the device, and choose what it does.
3. **Make a macro.** Choose **Macro** in that menu, or open **Macro Recorder**, and press **Record** (F9).
4. **Stop everything when you need to.** The big red button on **Home** stops every running macro and sound at once. You can give it a shortcut with a right-click.

More about the app:

- The X button hides the window and keeps macros and lights running. To quit, right-click the tray icon and choose **Quit**. The keyboard then goes back to the lights stored in its own memory.
- Each part can also be open in [windows of its own](FEATURES-DEVICEMACRO.md#many-windows).
- **Disable**, in the **⋯** menu at the top right of a device's page, lets go of that device so that another program can use it. It stays disabled, also after a restart, until you press **Enable**.
- **Devices**, in the same menu, lists everything that Windows sees, and the supported devices.

## VoiceMacro

Say a word, and its macro runs.

![VoiceMacro with words and their macros](docs/images/voicemacro.png)

1. Press **Add word** and write the word. Forms that mean the same go together with a comma, such as `jump, jumping`.
2. Press **Test** in the same window and say the word. It shows what was heard, its points, and whether the word would run its macro. **Edit** opens the same window later.
3. Choose what the word does.
4. Press **Listen**, or F7 also inside a game.

- The first start downloads the speech model (490 MB, 650 MB on disk) from GitHub. If the separate VoiceMacro app has it already, that one is used.
- The shortcut can work in two ways, which you choose under **Shortcut**. **Press** starts listening and the next press stops it. **Hold** keeps the microphone open only while the key is down.
- Words are recognized on your computer and are not sent anywhere. The usage statistics of the speech library are turned off.
- English and Finnish have been tried most.
- Each word has a card with its macro and how many times it has been heard. **Play** on the card plays the macro.
- **Threshold Level** sets how exact the match must be, and **Cooldown** how soon the word can run its macro again.
- **Play sounds on** is where the sounds of macros are heard. SoundMacro and the Launchpad's settings have the same setting.
- The words of the separate VoiceMacro app can be brought in with one button, which shows when they are on this computer.

## SoundMacro

Record a sound, and its macro runs when the sound plays again.

![SoundMacro listening, with the monitor that shows the matches](docs/images/soundmacro.png)

1. Choose what to listen to: everything a device plays, a microphone, or one window only (Windows 10 version 2004 or newer).
2. Press **Record**, and ClipMacro opens. Record the sound there with **Record** and **Stop**, cut and edit it, and press **Done, to SoundMacro**. You can also add a sound file.
3. Choose what the sound does, and press **Listen**, or F8 also inside a game.

- Each sound has a card with its wave, its macro and how many times it has been heard. **Play** on the card plays the recording.
- Silence at both ends of the sound is cut off, and 3 seconds are kept.
- **Find the level** sets the **Threshold Level** for you. Play the sound three times, and the app suggests a level that separates it from everything else. No macros run meanwhile.
- **+ Sample** adds another recording of the same sound, up to 5 in all. The one that matches best counts, so the sound is found also when it does not always sound the same.
- The monitor shows how well each sound matches. The dashed line is the **Threshold Level** it must reach.
- To bring in the sounds of the separate SoundMacro app, press **Bring them in** and choose its `SoundMacro.exe`.

### Good to know about both

- While listening, the wave beside **Listen** moves with what is heard. A word or sound that is recognized is marked on it, and its card flashes.
- The two buttons above the cards change between cards and rows, in both parts at once.
- The profile's **New**, **Copy**, **Rename**, **Delete** and **Automatic** are in the **⋯** menu beside it.
- Words and sounds belong to the profile. Their macros are in the same list as those of the devices.
- One macro runs at a time for the words, and one for the sounds. **Test mode** shows hits without running anything.
- While a profile has words or sounds, the shortcut F7 or F8 does not reach other programs. Press **Shortcut** on the page to use other keys. To free the key, clear the box of VoiceMacro or SoundMacro in **Settings > Shortcuts > General** on the home page.
- Close the separate VoiceMacro and SoundMacro apps, so that macros don't run twice.

## Good to know

- **Online games:** some of them ban macros. Check the rules of the game.
- **Programs that run as administrator** only accept macros if DeviceMacro also runs as administrator.
- **Low battery:** when the battery of a wireless mouse, keyboard or headset goes down to 20%, a small window tells it in the corner of the screen, and once more at half of that. It shows also while DeviceMacro is hidden, but not on top of a game that uses exclusive full screen. **Disable battery warning**, in the **⋯** menu of the device's page, stops it for that device.
- **Fault report:** **Settings > Log** makes a text file about a problem, without your name and the computer's name. You see all of it first, and nothing is sent anywhere.
- **Your files:** settings and the log are in `%APPDATA%\DeviceMacro`. **Settings > Log** on the home page opens that folder. Macro text is stored there as plain text, so don't put passwords in macros.

## Help

**The lights or the G-keys stopped.**
Press **⋯** at the top right of the device's page and choose **Reconnect**. Check that iCUE or other software of the device's maker is not running.

**A macro does not stop.**
Press **Stop all macros** on the home page, on the device's page, in SoundMacro or in VoiceMacro. It ends every running macro and lets go of its keys. [It can have a shortcut](FEATURES-DEVICEMACRO.md#stop-all-macros), which is the same in every part of the app.

**How do I update it?**
The app checks this repository's releases each time you open it, and when you press **Check for updates** on the home page. **Settings > General** there can make it look once a week, or only when you press the button. It downloads nothing until you press **Update now**. It then checks the file's SHA-256 checksum, puts it in place and restarts. A backup of your settings is made first, unless you turn that off in **Settings > Backup**.

**How do I remove it?**
Open **Settings > Apps > Installed apps** in Windows. Your macros and settings stay in `%APPDATA%\DeviceMacro`. Delete that folder to remove them too.

**How do I move my macros to another computer?**
Save them to one file with [Backup](FEATURES-DEVICEMACRO.md#backup), and restore it there.

## For developers

- [Building and releasing](DEVELOPMENT.md)
- [Credits](CREDITS.md): the projects that made this possible
- [Licenses of others' work](THIRD-PARTY.txt)
