using System.Globalization;

namespace DeviceMacro.Core;

/// <summary>The kinds of file a screenshot can be saved as.</summary>
public enum ShotFormat { Png, Jpg, WebP, Bmp }
/// <summary>What happens to a screenshot. Opened without saving it is only in ImageMacro until the person saves it.</summary>
public enum ShotAfter { Save, Open, SaveAndOpen }
/// <summary>What comes after the name in the files of screenshots, such as Screenshot_1.</summary>
public enum ShotName { DateTime, Time, Number, Letters, Random }

/// <summary>Takes screenshots for macros and saves them.</summary>
/// <param name="home">Where they go when the step has no folder.</param>
/// <param name="encode">Makes the contents of the file. The number is the quality, 1 to 100.</param>
public sealed class Screenshots(string home, Func<Picture, ShotFormat, int, byte[]> encode)
{
    public const int Quality = 90;
    public const string FirstName = "Screenshot";

    public string Home => home;

    /// <summary>Opens a picture in ImageMacro: the picture, the file it was saved to or null, whether the window waits on the taskbar, and whether it is a tab in a window that is open. Null where there is no ImageMacro.</summary>
    public Action<Picture, string?, bool, bool>? Open { get; set; }

    /// <summary>Only JPG and WebP leave something out to make the file smaller.</summary>
    public static bool HasQuality(ShotFormat f) => f is ShotFormat.Jpg or ShotFormat.WebP;

    public static string Extension(ShotFormat f) => "." + f.ToString().ToLowerInvariant();

    /// <summary>Takes the screenshot of a step, and returns the file it was saved to, or null when it only opens in ImageMacro. No other file is ever replaced.</summary>
    /// <param name="drawn">What the person drew, if the step asks for that.</param>
    public string? Take(IDesktop desk, MacroStep s, Area? drawn = null)
    {
        bool opens = s.Shot is ShotAfter.Open or ShotAfter.SaveAndOpen;
        if (opens && Open == null) throw new InvalidOperationException("There is no ImageMacro here to open the screenshot in.");
        var area = drawn ?? (s.Area == SearchArea.Window
            // Without the see-through edge that Windows has around every window.
            ? (desk.WindowArea("", "") ?? desk.FrontWindow() ?? throw new InvalidOperationException("No window is in front.")).Within(desk.Screens())
            : desk.AreaOf(s));
        if (area.IsEmpty) throw new InvalidOperationException(s.Area == SearchArea.Window ? "The window in front is not on the screen." : "The chosen area is not on the screen.");
        var picture = desk.Look(area);
        string? file = s.Shot == ShotAfter.Open ? null : Save(picture, s);
        if (opens) Open!(picture, file, s.OpensMinimized == true, s.OpenIn != OpenIn.Window);
        return file;
    }

    public byte[] Encode(Picture picture, ShotFormat format) => encode(picture, format, Quality);

    /// <summary>Saves a picture with the folder, name and file type of a step, and returns the file.</summary>
    public string Save(Picture picture, MacroStep s)
    {
        var now = DateTime.Now;
        var format = s.SaveAs ?? ShotFormat.Png;
        var data = encode(picture, format, Math.Clamp(s.Count ?? Quality, 1, 100));
        // A folder that is not a full path is counted from the usual one.
        string folder = Path.Combine(home, Environment.ExpandEnvironmentVariables((s.To ?? "").Trim().Trim('"')));
        Directory.CreateDirectory(folder);
        foreach (string name in Names(s, now, folder))
        {
            string file = Path.Combine(folder, name + Extension(format));
            FileStream to;
            try { to = new(file, FileMode.CreateNew); }
            catch (IOException) when (File.Exists(file)) { continue; } // another macro was first
            try { using (to) to.Write(data); }
            catch
            {
                File.Delete(file);
                throw;
            }
            return file;
        }
        throw new InvalidOperationException("No free name was found for the screenshot.");
    }

    /// <summary>Names without an extension that no picture in the folder has, the best first.</summary>
    static IEnumerable<string> Names(MacroStep s, DateTime now, string folder)
    {
        var endings = Enum.GetValues<ShotFormat>().Select(Extension).Append(".jpeg").ToHashSet(StringComparer.OrdinalIgnoreCase);
        var taken = Directory.EnumerateFiles(folder).Where(f => endings.Contains(Path.GetExtension(f))).Select(f => Path.GetFileNameWithoutExtension(f)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return All(s, now, taken).Where(n => !taken.Contains(n));
    }

    static IEnumerable<string> All(MacroStep s, DateTime now, HashSet<string> taken)
    {
        string start = Clean(s.Text) is { Length: > 0 } name ? name + "_" : "";
        // What the pictures of the same name have after it.
        var ends = taken.Where(n => n.StartsWith(start, StringComparison.OrdinalIgnoreCase)).Select(n => n[start.Length..]).Where(n => n.Length > 0).ToList();
        IEnumerable<string> Timed(string format)
        {
            string time = now.ToString(format, CultureInfo.InvariantCulture);
            return Enumerable.Range(1, 1_000_000).Select(n => n == 1 ? time : $"{time}_({n})");
        }
        var all = (s.Naming ?? ShotName.DateTime) switch
        {
            ShotName.Time => Timed("HH-mm-ss"),
            // Longer ones are dates or numbers of a camera, and words, which would make the count jump.
            ShotName.Number => Enumerable.Range(1 + ends.Where(n => n.Length <= 6 && n.All(char.IsAsciiDigit)).Select(int.Parse).DefaultIfEmpty(0).Max(), 1_000_000).Select(n => n.ToString(CultureInfo.InvariantCulture)),
            ShotName.Letters => Enumerable.Range(1 + ends.Where(n => n.Length <= 2 && n.All(char.IsAsciiLetterUpper)).Select(Count).DefaultIfEmpty(0).Max(), 1_000_000).Select(Letters),
            ShotName.Random => Enumerable.Range(0, 100).Select(_ => System.Security.Cryptography.RandomNumberGenerator.GetString("abcdefghijklmnopqrstuvwxyz0123456789", 10)),
            _ => Timed("yyyy-MM-dd_HH-mm-ss")
        };
        return all.Select(n => start + n);
    }

    /// <summary>Without the signs that Windows does not allow in the name of a file.</summary>
    public static string Clean(string? name) => string.Concat((name ?? "").Select(c => c < ' ' || "\\/:*?\"<>|".Contains(c) ? '_' : c)).Trim();

    /// <summary>A to Z, and then AA, AB and so on, like the columns of a table.</summary>
    public static string Letters(int n)
    {
        string all = "";
        for (; n > 0; n = (n - 1) / 26) all = (char)('A' + (n - 1) % 26) + all;
        return all;
    }

    static int Count(string letters) => letters.Aggregate(0, (n, c) => n * 26 + c - 'A' + 1);
}
