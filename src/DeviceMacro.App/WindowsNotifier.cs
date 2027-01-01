using System.Security;
using System.Text;
using Avalonia.Platform;
using Microsoft.Win32;
using static DeviceMacro.App.WindowsText;

namespace DeviceMacro.App;

/// <summary>Shows notifications of Windows. Its functions are called by their place in the interfaces of Windows.UI.Notifications, like in <see cref="WindowsText"/>.</summary>
static unsafe class WindowsNotifier
{
    /// <summary>Windows knows the sender by this, and keeps the person's choices about its notifications under it.</summary>
    const string Id = "DeviceMacro";
    static readonly Guid Manager = new("50ac103f-d235-4598-bbef-98fe4d1a3ad4"), Maker = new("04124b20-82c6-4229-b109-fd9ed4662b53"),
        Document = new("f7f3a506-1e87-42d6-bcfb-b8c809fa5494"), Loader = new("6cd0e74e-ee65-4489-9ebf-ca43e87ba637");
    static readonly Lock OneAtATime = new();
    static bool _known;

    /// <summary>Null when Windows took the notification, and otherwise why it does not show.</summary>
    public static string? Show(string title, string text, bool silent)
    {
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException("Notifications can be shown only on Windows.");
        lock (OneAtATime)
        {
            if (!_known) Introduce();
            _known = true;
        }
        Ready();
        using var things = new Things();
        nint xml = Make("Windows.Data.Xml.Dom.XmlDocument", in Document, things), loader = As(xml, in Loader, things), notification, notifier;
        nint content = Text(Content(title, text, silent));
        try { Try(((delegate* unmanaged<nint, nint, int>)Function(loader, 6))(loader, content)); }
        finally { Drop(content); }
        nint maker = things.Keep(Factory("Windows.UI.Notifications.ToastNotification", in Maker));
        Try(((delegate* unmanaged<nint, nint, nint*, int>)Function(maker, 6))(maker, xml, &notification));
        things.Keep(notification);
        nint manager = things.Keep(Factory("Windows.UI.Notifications.ToastNotificationManager", in Manager)), id = Text(Id);
        try { Try(((delegate* unmanaged<nint, nint, nint*, int>)Function(manager, 7))(manager, id, &notifier)); }
        finally { Drop(id); }
        things.Keep(notifier);
        Try(((delegate* unmanaged<nint, nint, int>)Function(notifier, 6))(notifier, notification));
        // Before the first notification of a program, Windows may not know the answer.
        int setting = 0;
        if (((delegate* unmanaged<nint, int*, int>)Function(notifier, 8))(notifier, &setting) < 0) return null;
        return setting switch
        {
            0 => null,
            1 => "Notifications from DeviceMacro are turned off in the settings of Windows, in System > Notifications.",
            3 => "The administrator of this computer has turned notifications off.",
            _ => "Notifications are turned off in the settings of Windows, in System > Notifications."
        };
    }

    /// <summary>The notification as Windows wants it. An empty one would have only the name of the program.</summary>
    internal static string Content(string title, string text, bool silent)
    {
        string Line(string t) => string.IsNullOrWhiteSpace(t) ? "" : $"<text>{SecurityElement.Escape(Clean(t))}</text>";
        return $"<toast><visual><binding template=\"ToastGeneric\">{Line(title)}{Line(text)}</binding></visual>{(silent ? "<audio silent=\"true\"/>" : "")}</toast>";
    }

    /// <summary>Without the characters that can't be in XML at all. They can come from the clipboard or a file. Windows shows a few lines at most, and does not take a very big notification.</summary>
    static string Clean(string text)
    {
        var clean = new StringBuilder();
        foreach (var r in text.ReplaceLineEndings("\n").EnumerateRunes())
        {
            if (clean.Length >= 1000) break;
            if (r.Value is '\n' or '\t' or >= 0x20 and not (0xFFFE or 0xFFFF)) clean.Append(r.ToString());
        }
        return clean.ToString();
    }

    /// <summary>Tells Windows the name and picture of the sender. Without this it does not show notifications of a program that is not in the Start menu with the same id.</summary>
    static void Introduce()
    {
        if (!OperatingSystem.IsWindows()) return;
        using var k = Registry.CurrentUser.CreateSubKey(@"Software\Classes\AppUserModelId\" + Id);
        k.SetValue("DisplayName", "DeviceMacro");
        try
        {
            if (!File.Exists(Paths.NotificationIcon))
            {
                byte[] icon;
                using (var from = AssetLoader.Open(new Uri("avares://DeviceMacro/icon.ico")))
                using (var all = new MemoryStream())
                {
                    from.CopyTo(all);
                    icon = Biggest(all.ToArray());
                }
                Directory.CreateDirectory(Path.GetDirectoryName(Paths.NotificationIcon)!);
                File.WriteAllBytes(Paths.NotificationIcon, icon);
            }
            k.SetValue("IconUri", Paths.NotificationIcon);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Write($"No picture for notifications: {e.Message}"); }
    }

    /// <summary>The biggest picture of an icon file, whose pictures are PNG files one after another.</summary>
    internal static byte[] Biggest(byte[] ico)
    {
        var (size, from) = Enumerable.Range(0, BitConverter.ToUInt16(ico, 4)).Select(i => (Size: BitConverter.ToInt32(ico, 6 + 16 * i + 8), From: BitConverter.ToInt32(ico, 6 + 16 * i + 12))).MaxBy(p => p.Size);
        return ico[from..(from + size)];
    }
}
