using System.Runtime.InteropServices;
using DeviceMacro.Core;
using SkiaSharp;
using static DeviceMacro.App.WindowsText;

namespace DeviceMacro.App;

/// <summary>The background picture of the desktop. The functions of Windows' IDesktopWallpaper are called by their place in it, like in <see cref="WindowsText"/>.</summary>
static unsafe partial class WindowsWallpaper
{
    [LibraryImport("ole32.dll")]
    private static partial int CoCreateInstance(in Guid kind, nint outer, uint where, in Guid what, out nint made);

    [StructLayout(LayoutKind.Sequential)]
    internal struct Sides { public int Left, Top, Right, Bottom; }

    static readonly Guid DesktopWallpaper = new("c2cf3110-460e-4fc1-b9d0-8a1c0c9cc4bd"), Wallpapers = new("b92b56a9-8b55-4e14-9a89-0199bbb6f93b");
    const uint AnyServer = 0x17;
    const int Set = 3, Current = 4, ScreenAt = 5, ScreenCount = 6, ScreenSides = 7, SetPosition = 10, GetPosition = 11;

    /// <summary>The kinds of files that Windows takes.</summary>
    public static readonly string[] Types = ["*.png", "*.jpg", "*.jpeg", "*.bmp", "*.gif"];

    /// <param name="screen">Counted from the left, from 1. Null is all screens.</param>
    public static void Change(string file, WallpaperFit fit, int? screen)
    {
        Check(file);
        using var things = new Things();
        nint wallpapers = Open(things);
        string? id = null;
        if (screen is { } wanted)
        {
            var screens = Screens(wallpapers);
            if (wanted < 1 || wanted > screens.Count) throw new InvalidOperationException($"There is no screen {wanted}. {(screens.Count == 1 ? "Only one is" : $"{screens.Count} are")} connected.");
            id = screens[wanted - 1];
        }
        Try(((delegate* unmanaged<nint, int, int>)Function(wallpapers, SetPosition))(wallpapers, (int)fit));
        fixed (char* on = id, path = file) Try(((delegate* unmanaged<nint, char*, char*, int>)Function(wallpapers, Set))(wallpapers, on, path));
    }

    /// <summary>Windows would show a black desktop instead of telling that it can't read a file.</summary>
    internal static void Check(string file)
    {
        using var read = File.OpenRead(file);
        using var codec = SKCodec.Create(read);
        if (codec?.EncodedFormat is not (SKEncodedImageFormat.Png or SKEncodedImageFormat.Jpeg or SKEncodedImageFormat.Bmp or SKEncodedImageFormat.Gif))
            throw new InvalidOperationException($"{Path.GetFileName(file)} can't be a wallpaper. Use a PNG, JPG, BMP or GIF picture.");
    }

    /// <summary>The picture and how it is placed now. The picture is empty when there is none.</summary>
    internal static (string File, WallpaperFit Fit) Now(int screen)
    {
        using var things = new Things();
        nint wallpapers = Open(things);
        int fit;
        Try(((delegate* unmanaged<nint, int*, int>)Function(wallpapers, GetPosition))(wallpapers, &fit));
        char* file;
        fixed (char* on = Screens(wallpapers)[screen - 1]) Try(((delegate* unmanaged<nint, char*, char**, int>)Function(wallpapers, Current))(wallpapers, on, &file));
        return (Take(file), (WallpaperFit)fit);
    }

    static nint Open(Things things)
    {
        Ready();
        Try(CoCreateInstance(in DesktopWallpaper, 0, AnyServer, in Wallpapers, out nint made));
        return things.Keep(made);
    }

    static List<string> Screens(nint wallpapers)
    {
        List<(string Id, Sides At)> all = [];
        uint count = Number(wallpapers, ScreenCount);
        for (uint i = 0; i < count; i++)
        {
            char* id;
            Try(((delegate* unmanaged<nint, uint, char**, int>)Function(wallpapers, ScreenAt))(wallpapers, i, &id));
            string name = Take(id);
            Sides at;
            // Windows remembers screens that are not connected now, and gives no place for them.
            fixed (char* n = name)
                if (((delegate* unmanaged<nint, char*, Sides*, int>)Function(wallpapers, ScreenSides))(wallpapers, n, &at) == 0) all.Add((name, at));
        }
        return InOrder(all);
    }

    internal static List<string> InOrder(IEnumerable<(string Id, Sides At)> screens) =>
        [.. screens.Where(s => s.At.Right > s.At.Left && s.At.Bottom > s.At.Top).OrderBy(s => s.At.Left).ThenBy(s => s.At.Top).Select(s => s.Id)];

    static string Take(char* text)
    {
        string s = text == null ? "" : new(text);
        Marshal.FreeCoTaskMem((nint)text);
        return s;
    }
}
