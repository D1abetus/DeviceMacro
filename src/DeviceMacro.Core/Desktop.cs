using System.Net;

namespace DeviceMacro.Core;

/// <summary>What macros can see and do on the computer, apart from pressing keys and buttons.</summary>
public interface IDesktop
{
    (int X, int Y)? MousePosition();
    /// <summary>All screens together.</summary>
    Area Screens();
    /// <summary>The window in front, or null when there is none.</summary>
    Area? FrontWindow();
    /// <summary>The program in front, or null when there is none or it is this app.</summary>
    FrontProgram? ProgramInFront();
    /// <summary>Windows shows its lock screen, or asks for the rights of an administrator. No program can type there.</summary>
    bool IsLocked() => false;
    /// <summary>A copy of what shows in an area of the screen.</summary>
    Picture Look(Area area);
    /// <summary>The same, but where a window of this app shows, the picture has holes, see <see cref="Picture.HasHoles"/>.</summary>
    Picture LookWithoutOurs(Area area);
    /// <summary>Reads the text in an area of the screen, line by line. The windows of this app are left out, because they tell what the macro looks for.</summary>
    IReadOnlyList<IReadOnlyList<ScreenWord>> ReadText(Area area, CancellationToken stop = default);
    /// <summary>Reads the text in any picture. The places are counted from its corner.</summary>
    IReadOnlyList<IReadOnlyList<ScreenWord>> ReadText(Picture picture) => throw new InvalidOperationException("Text can only be read in Windows.");
    /// <summary>Lets the person draw an area on the screen, and returns when the screen looks as it did before. Null when they gave up or did not begin in this many milliseconds. 0 is without a limit.</summary>
    Task<Area?> DrawArea(int timeout, CancellationToken stop);
    /// <summary>The barcodes and QR codes in an area of the screen. The windows of this app are left out.</summary>
    IReadOnlyList<ScreenCode> ReadCodes(Area area);
    /// <summary>Gets ready to recognize objects. The first time this downloads the network that does it.</summary>
    /// <param name="progress">Gets the part that is done, 0 to 1.</param>
    Task PrepareObjects(Action<double> progress, CancellationToken stop);
    /// <summary>The objects, such as people and animals, in an area of the screen. The windows of this app are left out.</summary>
    IReadOnlyList<ScreenObject> FindObjects(Area area, CancellationToken stop = default);
    bool IsWindowOpen(string program, string title);
    bool IsWindowInFront(string program, string title);
    void CloseWindow(string program, string title);
    /// <summary>The place and size of a window as the person sees them. Without a program and a title it is the window in front. Null when there is none.</summary>
    Area? WindowArea(string program, string title);
    /// <summary>The title of an open window, and its place unless it is minimized. Null when there is no such window.</summary>
    /// <param name="front">Only the window in front will do.</param>
    (string Title, Area? Area)? SeeWindow(string program, string title, bool front);
    /// <summary>Moves a window, changes its size, or both. What is null stays as it is.</summary>
    void PlaceWindow(string program, string title, int? x, int? y, int? width, int? height);
    /// <summary>The usual and the greatest see-through of a window, in percent. A window that does not show at all could not be found again.</summary>
    const int UsualSeeThrough = 30, MostSeeThrough = 90;
    /// <summary>Minimizes, maximizes or restores a window, keeps it on top of the others or makes it see-through. Without a program and a title it is the window in front.</summary>
    /// <param name="turn">Only for OnTop and SeeThrough.</param>
    /// <param name="seeThrough">In percent.</param>
    void ChangeWindow(string program, string title, WindowChange change, Turn turn, int seeThrough);
    /// <summary>Gives the keyboard from this app to the window behind it, without hiding anything. False when it did not go.</summary>
    bool LeaveFront();
    bool IsRunning(string program);
    /// <summary>The charge of the computer's own battery. Null when it has none.</summary>
    BatteryLevel? ComputerBattery();
    bool IsOnline(NetworkKind network);
    /// <summary>How busy or how warm the computer is now, in percent or degrees Celsius. The first time waits about a second for the measuring. Null when Windows does not tell it.</summary>
    Task<int?> Load(Load what, CancellationToken stop);
    /// <summary>For how many milliseconds the person has not touched the keyboard or mouse. What macros of this app do is not counted.</summary>
    long IdleTime();
    /// <summary>The programs that have a volume in Windows now, by name.</summary>
    IReadOnlyList<string> SoundPrograms();
    /// <summary>Sets the volume of a program, 0 to 100, and lets it be heard. Without a volume it is muted or unmuted: On is heard, like in OBS. False when Windows has no volume for it, because it is not open or has played nothing.</summary>
    bool ChangeSound(string program, int? volume, Turn turn);
    /// <summary>The volume of the whole computer, 0 to 100, or null without an output.</summary>
    int? SystemVolume();
    /// <summary>Sets the volume of the computer and lets it be heard. Without a volume it is muted or unmuted: On is heard.</summary>
    void SetSystemVolume(int? volume, Turn turn);
    /// <summary>Mutes or unmutes the microphone that Windows uses, for every program. On is heard.</summary>
    void SetMicrophone(Turn turn);
    /// <summary>Makes a sound device the one that Windows uses.</summary>
    /// <param name="name">A part of the name is enough.</param>
    /// <param name="playing">Speakers or headphones, and otherwise a microphone.</param>
    void UseSoundDevice(string name, bool playing);
    /// <summary>The brightness of every screen that lets it be changed, in percent. Throws when there is none.</summary>
    Task SetBrightness(int percent, CancellationToken stop);
    void TurnScreenOff();
    /// <summary>The dark look of Windows and its programs.</summary>
    void SetDarkMode(Turn turn);
    /// <summary>Keeps the computer and its screen from going to sleep by themselves, until it is turned off or this app closes.</summary>
    void KeepAwake(Turn turn);
    /// <summary>The names of the cameras.</summary>
    IReadOnlyList<string> Cameras();
    /// <summary>Takes a picture with a camera. Its light is on for a moment.</summary>
    /// <param name="camera">A part of the name, or empty for the first one.</param>
    Picture TakePhoto(string? camera, CancellationToken stop);
    /// <summary>Shows a picture, such as a QR code, and returns when the person has closed it.</summary>
    Task ShowPicture(Picture picture, string title, CancellationToken stop);
    /// <summary>Moves a file or folder to the Recycle Bin.</summary>
    void Recycle(string path);
    /// <summary>The text on the clipboard. Empty when there is none.</summary>
    string ClipboardText();
    /// <summary>A number that changes whenever something is put on the clipboard, also when it is the same as before or not text.</summary>
    uint ClipboardChanges();
    /// <summary>Null empties the clipboard.</summary>
    void SetClipboard(string? text);
    void Power(PowerAction action);
    /// <summary>Which virtual desktop is open, from 1, and how many there are. Null when Windows does not tell.</summary>
    (int Current, int Count)? VirtualDesktops();
    /// <summary>Changes the background picture of the desktop.</summary>
    /// <param name="fit">Windows has one way for all screens.</param>
    /// <param name="screen">Counted from the left, from 1. Null is all screens.</param>
    Task Wallpaper(string file, WallpaperFit fit, int? screen, CancellationToken stop);
    /// <summary>Opens or closes the On-Screen Keyboard of Windows, and returns when it is so.</summary>
    Task ScreenKeyboard(Turn turn, CancellationToken stop);
    /// <summary>The names of the printers in Windows.</summary>
    IReadOnlyList<string> Printers();
    /// <summary>Prints a file and returns when Windows has it all, or when another program has been asked to print it. Without a printer it goes to the default one.</summary>
    Task Print(string file, string? printer, CancellationToken stop);
    /// <summary>Prints a picture on one page.</summary>
    /// <param name="name">What the printer's list of documents calls it.</param>
    Task Print(Picture picture, string name, string? printer, CancellationToken stop);
    /// <summary>
    /// Runs a PowerShell command without a window and returns when it has ended. Null when it went well, and otherwise what went wrong.
    /// Stopping ends the command too, unless it runs as administrator: this app has no right to end that.
    /// </summary>
    /// <param name="output">Gets what the command wrote, before this returns. Windows does not give it from a command that runs as administrator.</param>
    Task<string?> PowerShell(string command, bool admin, CancellationToken stop, Action<string>? output = null);
    /// <summary>How many milliseconds a server, by its name or IP address, takes to answer a ping. Null when it does not in the time that is given.</summary>
    Task<int?> Ping(string host, int timeout, CancellationToken stop);
    /// <summary>The first IP address that DNS gives for a name, asked anew every time. Null when it gives none in this many milliseconds.</summary>
    Task<IPAddress?> Lookup(string name, int timeout, CancellationToken stop);
    /// <summary>Wi-Fi, Bluetooth and the other computers of the network.</summary>
    INetworkControl Network { get; }
    /// <summary>Shows a text and returns when the person has closed it.</summary>
    Task Message(string text, CancellationToken stop);
    /// <summary>Asks the person for a text, and returns when the program that was in front has the keyboard again. Null when they gave up.</summary>
    /// <param name="first">The answer that is in the field at first.</param>
    Task<string?> AskText(string question, string first, CancellationToken stop);
    /// <summary>Asks the person for a Yes or a No, and returns like <see cref="AskText"/>. Closing the window is a No.</summary>
    /// <param name="listening">Done when the answer can be said too. Null when it can only be pressed.</param>
    Task<bool> AskYesNo(string question, CancellationToken stop, Task? listening = null);
    /// <summary>Lets the person choose what the step says, and returns like <see cref="AskText"/>. Null when they gave up.</summary>
    Task<string?> Choose(MacroStep s, CancellationToken stop);
    /// <summary>Shows a notification of Windows and returns at once. Null when Windows took it, and otherwise why it does not show.</summary>
    string? Notify(string title, string text, bool silent);
}

public enum SeenKind { Key, Button, Move, Wheel }

/// <summary>Something the person did with the keyboard or mouse, seen before other programs get it.</summary>
/// <param name="Key">Key id, or null for a key that macros don't know.</param>
/// <param name="Amount">For the wheel: 120 for each notch, up and right being positive.</param>
/// <param name="Made">Made by a program and not by a hand.</param>
public readonly record struct SeenInput(SeenKind Kind, string? Key, MouseButton Button, bool Down, int X, int Y, int Amount, bool Sideways, bool Made, bool Ours, long Time)
{
    /// <summary>The left Ctrl that Windows adds to AltGr in many languages.</summary>
    public const string AltGr = "AltGr";
    /// <summary>What macros have no key for: a media key by its id in <see cref="KeyMap"/>, or <see cref="AltGr"/>.</summary>
    public string? Other { get; init; }
}

/// <summary>Watches the keyboard and mouse for as long as somebody needs it, and not longer.</summary>
public interface IInputWatcher
{
    /// <summary>
    /// The function is called for every key or mouse event, on a thread that must not wait. Returning true keeps the event from other programs.
    /// Disposing the result ends it.
    /// </summary>
    IDisposable Watch(bool keys, bool mouse, Func<SeenInput, bool> seen);
}

/// <summary>
/// Hears the mouse buttons that Windows has no name for, from the sixth one on. All that Windows tells about them is that the mouse sent
/// something without movement, wheel or a known button: not which button it was, nor whether it went down or up.
/// </summary>
public interface INamelessButtons
{
    /// <summary>The function is called for every such event of Logitech's device with this USB id. Disposing the result ends it.</summary>
    /// <param name="plug">Tells it from another one of the same model.</param>
    IDisposable Watch(int product, string plug, Action happened);
}

/// <summary>The answers of an <see cref="IDesktop"/> to the conditions and searches of macro steps.</summary>
public static class DesktopQuestions
{
    /// <summary>Where the step's X and Y are on the screen.</summary>
    public static (int X, int Y) SpotOf(this IDesktop desk, MacroStep s)
    {
        if (s.InWindow != true) return (s.X ?? 0, s.Y ?? 0);
        var front = desk.FrontWindow() ?? throw new InvalidOperationException("No window is in front.");
        return (front.X + (s.X ?? 0), front.Y + (s.Y ?? 0));
    }

    /// <summary>The part of the screen that a step looks at.</summary>
    public static Area AreaOf(this IDesktop desk, MacroStep s, int width = 1, int height = 1)
    {
        var screens = desk.Screens();
        var area = s.Area switch
        {
            SearchArea.Window => desk.FrontWindow() ?? default,
            SearchArea.Region when s.Region is [var x, var y, var w, var h] => new Area(x, y, w, h),
            SearchArea.Region => default,
            SearchArea.Place => desk.SpotOf(s) is var (px, py) ? new Area(px, py, width, height) : default,
            _ => screens
        };
        return area.Within(screens);
    }

    /// <summary>A copy of what shows in the window in front, without the see-through edge that Windows has around every window.</summary>
    public static Picture LookAtFront(this IDesktop desk)
    {
        var area = (desk.WindowArea("", "") ?? desk.FrontWindow() ?? throw new InvalidOperationException("No window is in front.")).Within(desk.Screens());
        if (area.IsEmpty) throw new InvalidOperationException("The window in front does not show on the screen.");
        return desk.Look(area);
    }

    public static (int X, int Y)? FindPixel(this IDesktop desk, MacroStep s)
    {
        if (!Rgb.TryParse(s.Color, out var color)) throw new InvalidOperationException("No color is chosen.");
        var area = desk.AreaOf(s);
        if (area.IsEmpty) return null;
        return desk.Look(area).Find(color, s.Tolerance ?? 0) is var (x, y) ? (area.X + x, area.Y + y) : null;
    }

    /// <summary>The place of the image, or of the part of it inside the frame, on the screen.</summary>
    public static Area? FindImage(this IDesktop desk, MacroStep s, CancellationToken stop = default) => desk.LookForImage(s, stop).Found?.Area;

    /// <summary>The place of the image, and when it is not found in any size, the one that looks most like it.</summary>
    public static (Likeness? Found, Likeness? Nearest) LookForImage(this IDesktop desk, MacroStep s, CancellationToken stop = default)
    {
        var image = Picture.Parse(s.Image) ?? throw new InvalidOperationException("No image is chosen.");
        var frame = image.FrameOf(s.Frame);
        image = image.Cut(frame);
        // The step's coordinate is that of the whole image.
        if (s.Area == SearchArea.Place && (frame.X, frame.Y) != (0, 0))
        {
            s = s.Copy();
            (s.X, s.Y) = ((s.X ?? 0) + frame.X, (s.Y ?? 0) + frame.Y);
        }
        var area = desk.AreaOf(s, image.Width, image.Height);
        if (area.IsEmpty || !s.FindsSizes && (area.Width < image.Width || area.Height < image.Height)) return default;
        var screen = desk.Look(area);
        // The same pixels are found faster and more surely than something that only looks like them.
        if (screen.Find(image, s.Tolerance ?? 0, stop) is var (x, y)) return (new(new(area.X + x, area.Y + y, image.Width, image.Height), 1, 1), null);
        if (!s.FindsSizes) return default;
        var all = SizeSearch.Find(screen, image, s.Tolerance ?? 0, stop);
        Likeness? OnScreen(Likeness? l) => l is { } f ? f with { Area = f.Area with { X = f.Area.X + area.X, Y = f.Area.Y + area.Y } } : null;
        return (OnScreen(SizeSearch.Choose(all, s.Alike ?? SizeSearch.UsualAlike)), OnScreen(all.Count > 0 ? all[0] : null));
    }

    /// <summary>Whether an image that must go away can't be seen any more. Where nothing can be looked at now, such as when no window is in front, it has not gone.</summary>
    public static bool ImageGone(this IDesktop desk, MacroStep s, CancellationToken stop = default) => !desk.AreaOf(s).IsEmpty && desk.FindImage(s, stop) == null;

    /// <summary>How many milliseconds the answer of the step's server takes, or null when it does not answer.</summary>
    public static Task<int?> ServerAnswers(this IDesktop desk, MacroStep s, CancellationToken stop)
    {
        if (string.IsNullOrWhiteSpace(s.Target)) throw new InvalidOperationException("No server to ping is given.");
        string host = ServerPing.HostOf(s.Target);
        if (host.Length == 0) throw new InvalidOperationException($"{s.Target.Trim()} is not the address of a server.");
        return desk.Ping(host, MacroRunner.Clamp(s.TimeoutMs) is > 0 and var ms ? ms : ServerPing.UsualTime, stop);
    }

    /// <summary>The IP address that DNS gives for the step's name, or null.</summary>
    public static Task<IPAddress?> AddressFromDns(this IDesktop desk, MacroStep s, CancellationToken stop)
    {
        if (string.IsNullOrWhiteSpace(s.Target)) throw new InvalidOperationException("No name to ask from DNS is given.");
        string host = ServerPing.HostOf(s.Target);
        if (host.Length == 0) throw new InvalidOperationException($"{s.Target.Trim()} is not the name of a server.");
        if (IPAddress.TryParse(host, out _)) throw new InvalidOperationException($"{host} is an IP address already. This step needs a name, such as google.com.");
        return desk.Lookup(host, MacroRunner.Clamp(s.TimeoutMs) is > 0 and var ms ? ms : ServerPing.UsualTime, stop);
    }

    /// <summary>The first text of the step's list that is on the screen.</summary>
    public static FoundText? FindText(this IDesktop desk, MacroStep s, CancellationToken stop = default)
    {
        if (s.Texts?.Any(t => !string.IsNullOrWhiteSpace(t)) != true) throw new InvalidOperationException("No text to look for is given.");
        var area = desk.AreaOf(s);
        return area.IsEmpty ? null : ScreenText.Find(desk.ReadText(area, stop), s.Texts, s.WholeWords == true);
    }

    /// <summary>One of the codes in an area.</summary>
    static ScreenCode? CodeIn(this IDesktop desk, Area area, WhichPlace which, Func<ScreenCode, bool>? fits = null)
    {
        List<ScreenCode> codes = [.. desk.ReadCodes(area).Where(c => fits?.Invoke(c) != false)];
        return ScreenText.Choose([.. codes.Select(c => c.Area)], which, area, desk.MousePosition()) is { } place ? codes.First(c => c.Area == place) : null;
    }

    /// <summary>The topmost code of an area that a step reads.</summary>
    public static ScreenCode? CodeToRead(this IDesktop desk, MacroStep s, Area area)
    {
        if (area.IsEmpty) return null;
        // A code needs some of the empty space around it, and people draw close to its edges.
        const int edge = 20;
        if (s.Area == SearchArea.Drawn) area = new Area(area.X - edge, area.Y - edge, area.Width + 2 * edge, area.Height + 2 * edge).Within(desk.Screens());
        return desk.CodeIn(area, WhichPlace.Top);
    }

    /// <summary>All the objects that the step looks for.</summary>
    public static List<ScreenObject> FindObjects(this IDesktop desk, MacroStep s, CancellationToken stop = default)
    {
        var area = desk.AreaOf(s);
        return area.IsEmpty ? [] : ScreenObjects.Wanted(desk.FindObjects(area, stop), s);
    }

    /// <summary>The barcode or QR code that the step wants of those that are in its part of the screen.</summary>
    public static ScreenCode? FindCode(this IDesktop desk, MacroStep s)
    {
        var area = desk.AreaOf(s);
        return area.IsEmpty ? null : desk.CodeIn(area, s.Which ?? WhichPlace.Top, c => s.Test == null || Same(c.Text, s));
    }

    /// <summary>Whether a text is what the step compares it with.</summary>
    static bool Same(string now, MacroStep s) => s.Test switch
    {
        TextTest.Empty => now.Length == 0,
        TextTest.Contains => now.Contains(s.Text ?? "", StringComparison.OrdinalIgnoreCase),
        _ => now.ReplaceLineEndings("\n") == (s.Text ?? "").ReplaceLineEndings("\n")
    };

    /// <summary>Whether the pixel at the step's own spot has its color.</summary>
    public static bool PixelMatches(this IDesktop desk, MacroStep s) => desk.PixelSeen(s) == true;

    /// <summary>Whether the pixel that is waited for is as the step wants it. What can't be seen now, such as when no window is in front, is waited for too.</summary>
    public static bool PixelReady(this IDesktop desk, MacroStep s) => !(s.InWindow == true && desk.FrontWindow() == null) && desk.PixelSeen(s) == (s.Not != true);

    /// <summary>Null when the spot is not on the screen.</summary>
    static bool? PixelSeen(this IDesktop desk, MacroStep s)
    {
        if (!Rgb.TryParse(s.Color, out var color)) throw new InvalidOperationException("No color is chosen.");
        var (x, y) = desk.SpotOf(s);
        var spot = new Area(x, y, 1, 1).Within(desk.Screens());
        return spot.IsEmpty ? null : Picture.Near(desk.Look(spot)[0, 0], color, s.Tolerance ?? 0);
    }

    public static bool ProgramRuns(this IDesktop desk, MacroStep s) =>
        string.IsNullOrWhiteSpace(s.Target) ? throw new InvalidOperationException("No program is chosen.") : desk.IsRunning(s.Target);

    public static bool ClipboardMatches(this IDesktop desk, MacroStep s) => Same(desk.ClipboardText(), s);
}
