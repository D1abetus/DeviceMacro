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

## If the lights or G-keys stop

Press **Reconnect** at the top. **Stop all macros** ends every running macro and lets go of its keys.

## Updates

The app checks this repository's releases when it starts and every 6 hours. It downloads a newer version, checks its
SHA-256 checksum and puts it in place. The new version runs from the next start, or at once with **Restart now**.
Turn this off with **Update automatically**.

To publish a version, raise `<Version>` in `src/DeviceMacro.App/DeviceMacro.App.csproj` on `main`.
GitHub then tests, builds and releases it.

## Build

Needs the .NET 10 SDK.

    dotnet test tests/DeviceMacro.Tests
    dotnet publish src/DeviceMacro.App -c Release -r win-x64 -o publish

`DeviceMacro.Core` holds macros, lighting, profiles and the keyboard protocol, and has no Windows code.
`DeviceMacro.App` holds the window, USB access and Windows input.
A new device needs its own finder and link (`IKeyboardFinder`, `IKeyboardLink`), protocol and key map.

Protocol knowledge comes from the reverse engineering done by the ckb-next and OpenRGB projects.
