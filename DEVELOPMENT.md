# Building and releasing

How to build [DeviceMacro](README.md) from its source, and how a new version is published.

## Build

You need the .NET 10 SDK, and [Inno Setup 6](https://jrsoftware.org/isinfo.php) for the installer.

```powershell
dotnet test tests/DeviceMacro.Tests
dotnet publish src/DeviceMacro.App -c Release -r win-x64 -o publish
ISCC /DAppVersion=1.2.3 installer\DeviceMacro.iss
```

## Publish a version

1. Raise `<Version>` in `src/DeviceMacro.App/DeviceMacro.App.csproj`.
2. Add the news of the version to `src/DeviceMacro.App/News.cs`. A test checks that they are there.
3. Merge to `main`. GitHub then tests, builds and releases it.

The app finds the new version by itself and offers it.

## The code

| Folder | What is in it |
| --- | --- |
| `src/DeviceMacro.Core` | Macros, lighting, profiles and the keyboard protocol. It has no Windows code. |
| `src/DeviceMacro.App` | The window, USB access and Windows input. |
| `tests/DeviceMacro.Tests` | The tests. With the environment variable `SHOTS` set to an existing folder, they also save pictures of the windows there. |
| `installer`, `tools` | The installer, and the scripts that test the finished program. |

### A new device

It needs these:

- A finder and a link of its own, such as `IMouseFinder` and `IHidppLink`, `ILaunchpadFinder` and `ILaunchpadLink`, or `IDeckFinder` and `IDeckLink`.
- A session (`IDeviceSession`) that plays its `DeviceSetup`.
- A `DevicePage` for its tab.
- A line in the [list of supported devices](SUPPORTED-DEVICES.md).

### The settings file

- Settings of older versions are converted when they are first read, and the old file is kept as `settings.json.before-0.12`.
- Every start that can read the settings keeps a copy of them as `settings.json.last-good`. If `settings.json` is damaged later, such as by a power cut, that copy is used.

## Texts on GitHub

| File | What goes there |
| --- | --- |
| [README.md](README.md) | What the app is, installing it, and help. Kept short. |
| `FEATURES-*.md` | Every function of each part. A new macro step gets a line in the table of its menu. |
| [SUPPORTED-DEVICES.md](SUPPORTED-DEVICES.md) | The devices, and which ones are tested. |
| `docs/release-notes` | The texts of the releases, one file for each. A change on `main` updates them on GitHub. |
| [CREDITS.md](CREDITS.md) | The projects whose knowledge or code is used. |
| [THIRD-PARTY.txt](THIRD-PARTY.txt) | The licenses of the parts that are in the program. |
