# DeviceMacro

Sets macros on the G-keys and changes every light of a Corsair K95 RGB Platinum, sets the buttons of Logitech G203, G305, G402, G403, G502, G900, G PRO Wireless, M705 and MX Master mice and of many Razer, SteelSeries and ASUS mice, the G-keys of a G915, the macro keys of newer Corsair keyboards, a Razer BlackWidow V4 Pro and keyboards of Keychron and Lemokey, a G27 wheel, the side buttons of a Corsair Scimitar and a Razer Naga Epic Chroma mouse, and the macro keys of a Microsoft SideWinder X4, looks after a Powerplay mat, turns a Novation Launchpad, an Elgato Stream Deck, a game controller, a steering wheel or a flight stick into a macro keyboard, and changes the settings of a SteelSeries Arctis Nova Pro Wireless, without iCUE, Razer Synapse, G HUB, Logi Options+, the Stream Deck app or SteelSeries GG.
It also runs macros when you say a word (**VoiceMacro**) or when a sound plays (**SoundMacro**).
It uses the USB and MIDI support built into Windows and installs no driver. Only macros that press a [game controller](FEATURES-DEVICEMACRO.md#game-controllers) need one, which you install yourself.

## Supported devices

Keyboards, mice, game controllers, wheels, flight sticks, Launchpads, Stream Decks and more: see the **[list of all supported devices](SUPPORTED-DEVICES.md)**.

## Features

The lists of features tell every function and what it does:

- **[DeviceMacro](FEATURES-DEVICEMACRO.md):** what the buttons of your devices can do, lights and speeds, profiles that change by the program in front, OBS and Discord, settings, backup, and the pages of the devices.
- **[Macro Recorder](FEATURES-MACRO-RECORDER.md):** recording and playing macros, and every step that a macro can have, from keys and clicks to finding images and texts on the screen.
- **[ClipMacro](FEATURES-CLIPMACRO.md):** recording, editing and converting sound clips.
- **[ImageMacro](FEATURES-IMAGEMACRO.md):** editing images and screenshots, and making and reading QR codes and barcodes.
- **[VideoMacro](FEATURES-VIDEOMACRO.md):** cutting and joining videos, with texts, images, music and transitions.
- **[VoiceMacro](#voicemacro)** and **[SoundMacro](#soundmacro)** run a macro when you say a word or when a sound plays. They are below.

## Install it

1. Quit iCUE, Razer Synapse, G HUB, Logi Options+, the Stream Deck app, Launchpad Macro, Ableton Live and other software that uses the devices.
2. Download [DeviceMacro-Setup.exe](https://github.com/D1abetus/DeviceMacro/releases/latest/download/DeviceMacro-Setup.exe) and run it. The file is not signed, so Windows may warn: choose **More info**, then **Run anyway**.
   DeviceMacro is then in the Start menu. It is installed for your user only and needs no administrator rights.
3. The left edge has **Home**, **DeviceMacro** for the devices, **Macro Recorder** for making macros, **SoundMacro** for recorded sounds, **VoiceMacro** for spoken words, **[ClipMacro](FEATURES-CLIPMACRO.md)** for making sound clips, **[ImageMacro](FEATURES-IMAGEMACRO.md)** for images and **[VideoMacro](FEATURES-VIDEOMACRO.md)** for videos. The arrow on top shrinks it to pictures.
   The row at the bottom of **Home** shows which macros are running and which devices are connected, with the battery of the wireless ones. The big red emergency button beside the logo stops every running macro and sound at once, and lets go of their keys and mouse buttons. The macros can be started again right after.
   The small button on each opens that part in a window of its own, and each press opens one more. The part stays in the main window too. See [Many windows](FEATURES-DEVICEMACRO.md#many-windows).
4. Each connected device that is supported gets its own tab at the top, with a picture of the device. Drag the tabs with the mouse to put them in the order you like. Its line turns green when it is connected. **Devices** lists everything that Windows sees, and below that the supported devices. It has the same marks as the [list of supported devices](SUPPORTED-DEVICES.md).
5. **Disable**, in the **⋯** menu at the top right, lets go of the open device so that another program can use it. It stays disabled, also after a restart, until you press **Enable**. The other devices go on working.

To remove it, open **Settings > Apps > Installed apps** in Windows. Your macros and settings stay in `%APPDATA%\DeviceMacro`; delete that folder to remove them too.
`DeviceMacro.exe` in the [releases](https://github.com/D1abetus/DeviceMacro/releases/latest) is the same program without an installer. Both use the same settings.

The X button hides the window and keeps macros and lights running. To stop, right-click the tray icon and choose **Quit**.
The keyboard then goes back to the lights stored in its own memory.

## Good to know

- When the battery of a wireless mouse, keyboard or headset goes down to 20%, a small window tells it in the corner of the screen, and once more at half of that. It shows also while DeviceMacro is hidden, but not on top of a game that uses exclusive full screen. **Disable battery warning**, in the **⋯** menu at the top right of each device's page, stops it for that device.
- A game or program running as administrator only accepts macros if DeviceMacro also runs as administrator.
- Some online games ban macros. Check the rules of the game.
- Settings and the log are in `%APPDATA%\DeviceMacro`. **Settings > Log** on the home page opens that folder. Macro text is stored there as plain text.
- The K95 Platinum **XT** uses a different protocol and is not supported yet.

## VoiceMacro

Say a word, and its macro runs. Speech is recognized on your computer and is not sent anywhere.

- Press **Add word**, write the word and choose what it does. Forms that mean the same go together with a comma, such as `jump, jumping`.
- Press **Listen**, or F7 also inside a game. The first start downloads the speech model (490 MB, 650 MB on disk) from GitHub. If the separate VoiceMacro app has it already, that one is used. The words are recognized on your computer, and the usage statistics of the speech library are turned off.
- **Play sounds on** is where the sounds of macros are heard. SoundMacro and the Launchpad's settings have the same setting.
- English and Finnish have been tried most. **Threshold Level** sets how exact the match must be, and **Cooldown** how soon the word can run its macro again.
- The words of the separate VoiceMacro app can be brought in with one button, which shows when they are on this computer.

## SoundMacro

Record a sound, and its macro runs when the sound plays again.

- Listen to everything a device plays, to a microphone, or to one window only (Windows 10 version 2004 or newer).
- Press **Record**, and ClipMacro opens. Record the sound there with **Record** and **Stop**, cut and edit it, and press **Done, to SoundMacro**. It records what SoundMacro listens to. You can also add a sound file. Silence at both ends is cut off, and 3 seconds are kept.
- Press **Listen**, or F8 also inside a game. The monitor shows how well each sound matches, and the dashed line is the **Threshold Level** it must reach.
- To bring in the sounds of the separate SoundMacro app, press **Bring them in** and choose its `SoundMacro.exe`.

Good to know about both:

- Words and sounds belong to the profile. Their macros are in the same list as those of the devices.
- One macro runs at a time for the words, and one for the sounds. **Test mode** shows hits without running anything.
- While a profile has words or sounds, its shortcut does not reach other programs. The **Listen** button shows the shortcut. Press **Shortcut** on the page to use other keys. To free the key, clear **F7 starts and stops** or **F8 starts and stops** in **Settings > Shortcuts > General** on the home page.
- Close the separate VoiceMacro and SoundMacro apps, so that macros don't run twice.

## If the lights or G-keys stop

Press **⋯** at the top right and choose **Reconnect**. **Stop all macros**, in the same row, and on the profile row of SoundMacro and VoiceMacro, ends every running macro and lets go of its keys. Its shortcut is the same in every part of the app. Choose it on the home page, with a right-click on the red button or in **Settings > Shortcuts > General**, or in the settings of each part.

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
Every start that can read the settings keeps a copy of them as `settings.json.last-good`. If `settings.json` is damaged later, such as by a power cut, that copy is used.

Mouse protocol knowledge (HID++ 2.0) comes from the [Solaar](https://github.com/pwr-Solaar/Solaar), [libratbag](https://github.com/libratbag/libratbag) and [hidpp](https://github.com/cvuchener/hidpp) projects, and for the MX Master 4 also from [OpenLogi](https://github.com/AprilNea/OpenLogi). The places of the buttons on the G900 and G PRO Wireless come from [Piper](https://github.com/libratbag/piper), the G-keys of the G915 also from [these notes](https://gist.github.com/myaiexp/ce62498e0d702f2a3b289be58218822c), and the buttons of the old M705 from the Linux kernel. The force commands of the G27 come from [new-lg4ff](https://github.com/berarma/new-lg4ff). The order of the G27's axes and buttons comes from [ps5-wheel-adapter](https://github.com/Meudo31/ps5-wheel-adapter). The other commands of the G27 and the keys of the SideWinder X4 come from the Linux kernel too. The keys of the G915 X come from the OpenGHub-g915-910 project. The reports of the SideWinder X4 come from [sidewinderd](https://github.com/tolga9009/sidewinderd). The commands of the SteelSeries mice come from [rivalcfg](https://github.com/flozz/rivalcfg), those of the ROG Spatha X from libratbag, and the buttons of the Razer mice from [openrazer-win](https://pypi.org/project/openrazer-win/). The commands of the Naga come from [OpenRazer](https://openrazer.github.io) and [OpenMouse](https://www.npmjs.com/package/@openmouse/protocol); only facts were used, no code. The numbers and buttons of the game controllers from other makers, and of the wheels and flight sticks, come from [SDL](https://github.com/libsdl-org/SDL), [SDL_GameControllerDB](https://github.com/mdqinc/SDL_GameControllerDB), the Linux kernel, [these notes about wheels](https://docs.librecorsa.org/porting/wheel-hardware/), [hid-tmff2](https://github.com/Kimplul/hid-tmff2) and [Oversteer](https://github.com/berarma/oversteer).
Headset protocol knowledge comes from [HeadsetControl](https://github.com/Sapd/HeadsetControl), [nova-chatmix-linux](https://github.com/Dymstro/nova-chatmix-linux) and [OpenChatMix](https://github.com/Omjihn/OpenChatMix).
Stream Deck protocol knowledge comes from [Elgato](https://docs.elgato.com/streamdeck/hid/) and the [python-elgato-streamdeck](https://github.com/abcminiuser/python-elgato-streamdeck) project, and for the Galleon 100 SD from [node-elgato-stream-deck](https://github.com/Julusian/node-elgato-stream-deck).
Recognizing sounds comes from SoundClicker by remon2208, and speech uses NVIDIA's Parakeet and Silero VAD with ONNX Runtime. Separating vocals uses the UVR-MDX-NET-Voc_FT model of [Ultimate Vocal Remover](https://github.com/Anjok07/ultimatevocalremovergui) by Anjok07 and its developers. Objects are recognized with the YOLOX-m network of [YOLOX](https://github.com/Megvii-BaseDetection/YOLOX) by Megvii. Barcodes and QR codes are read with [ZXing-C++](https://github.com/zxing-cpp/zxing-cpp). Licenses are in [THIRD-PARTY.txt](THIRD-PARTY.txt).
The older Logitech keyboards, the G13 and the PowerMate are known from the Linux kernel, the X-keys from [xkeys](https://github.com/SuperFlyTV/xkeys), the Ajazz AKP153 from [ajazz-control-center](https://github.com/Aiacos/ajazz-control-center) and [deck-commander](https://github.com/tysongf/deck-commander), and the newer wheels from [LibreCorsa](https://docs.librecorsa.org/porting/wheel-hardware/) and [linux-steering-wheels](https://github.com/JacKeTUs/linux-steering-wheels). Only facts were used, no code.
Sounds are played with [NAudio](https://github.com/naudio/NAudio).
The K100, K55 RGB PRO and Vanguard Air 99 are known from [OpenLinkHub](https://github.com/jurkovic-nikola/OpenLinkHub) and ckb-next, the macro keys of the BlackWidow from [openrazer-win](https://pypi.org/project/openrazer-win/), and the keyboards of Keychron from [VIA](https://www.caniusevia.com/docs/specification) and QMK. Only facts were used, no code.
Keyboard protocol knowledge comes from the reverse engineering done by the ckb-next, OpenRGB and [corsair-protocol](https://github.com/davidedg/corsair-protocol) projects.
