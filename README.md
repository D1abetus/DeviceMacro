# DeviceMacro

Sets macros on the G-keys and changes every light of a Corsair K95 RGB Platinum, without iCUE.
It uses the USB keyboard support built into Windows and installs no driver.

## Run it

1. Quit iCUE and other RGB software if any is running.
2. Download `DeviceMacro.exe` from the [latest release](https://github.com/D1abetus/DeviceMacro/releases/latest), put it in a folder of yours and start it. The file is not signed, so Windows may warn: choose **More info**, then **Run anyway**.
3. The top line turns green when the keyboard is connected.

The X button hides the window and keeps macros and lights running. To stop, right-click the tray icon and choose **Quit**.
The keyboard then goes back to the lights stored in its own memory.

## What it does

- **Lights:** color per key, the 19-part light bar, brightness, and Static, Breathing, Rainbow wave, Color cycle or Off.
- **Lights in the keyboard's memory:** save the lights to one of the keyboard's three profiles, and they show without the app.
- **Macros:** each G-key plays a list of steps: keys, shortcuts, text, waits, mouse clicks and moves, opening a program, file or website,
  bringing a window to the front, and media control. Record keys or add steps, then remove or reorder them.
  A macro can run once, repeat while held, or start and stop.
- **Profiles:** each has its own macros and lights. The keyboard's profile key switches to the next one.
- The keyboard's brightness key steps the brightness, and its lock key turns the Windows key off and on.

The keyboard picture shows the Nordic layout. Clear **Nordic layout** for the American one.

Normal typing never passes through the app; only the G-keys and the profile, brightness and lock keys report to it.

## Good to know

- A game or program running as administrator only accepts macros if DeviceMacro also runs as administrator.
- Some online games ban macros. Check the rules of the game.
- Settings and the log are in `%APPDATA%\DeviceMacro`. Macro text is stored there as plain text.
- The K95 Platinum **XT** uses a different protocol and is not supported yet.

## Lights in the keyboard's memory

On the **Lights** tab, press **Save to keyboard** and choose a keyboard profile. The app writes there only when you do this.

- Only lights are saved. Macros need the app running.
- The memory holds 5 colors besides black. Rainbow wave uses the keyboard's own version at full brightness.
- Lighting files are the only thing replaced. Macros already stored on the keyboard stay. An empty profile is set up first.
- The first save copies the old lights to `%APPDATA%\DeviceMacro\keyboard-backup`. **Old lights** puts them back.
- The saved lights are read back and compared. If saving is cut off, that profile can stay dark until you save again.
- iCUE keeps its own copy of each profile there, so it would still show the old lights.
- This works only with firmware 3.29, the version these commands are known on.

## If the lights or G-keys stop

Press **Reconnect** at the top. **Stop all macros** ends every running macro and lets go of its keys.

## Updates

The app checks this repository's releases each time you open it, and when you press **Check for updates**.
It downloads nothing until you press **Update now**. It then checks the file's SHA-256 checksum, puts it in place and restarts.

To publish a version, raise `<Version>` in `src/DeviceMacro.App/DeviceMacro.App.csproj` on `main`.
GitHub then tests, builds and releases it.

## Build

Needs the .NET 10 SDK.

    dotnet test tests/DeviceMacro.Tests
    dotnet publish src/DeviceMacro.App -c Release -r win-x64 -o publish

`DeviceMacro.Core` holds macros, lighting, profiles and the keyboard protocol, and has no Windows code.
`DeviceMacro.App` holds the window, USB access and Windows input.
A new device needs its own finder and link (`IKeyboardFinder`, `IKeyboardLink`), protocol and key map.

Protocol knowledge comes from the reverse engineering done by the ckb-next, OpenRGB and [corsair-protocol](https://github.com/davidedg/corsair-protocol) projects.
