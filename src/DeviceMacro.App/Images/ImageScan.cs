using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using DeviceMacro.Core;
using SkiaSharp;

namespace DeviceMacro.App.Images;

/// <summary>Reads QR codes and barcodes.</summary>
public sealed partial class ImagePart
{
    void AskScan()
    {
        if (_busy || _inPanel || _view.Busy) return;
        bool open = true;
        int asked = 0;
        var found = Ui.Column();

        void Show(IReadOnlyList<ScreenCode> codes, string where)
        {
            found.Children.Clear();
            found.Children.Add(Ui.Hint(codes.Count switch { 0 => $"No code was found {where}. Try a sharper or bigger picture of it, with some empty room around the code.", 1 => $"1 code {where}", _ => $"{codes.Count} codes {where}" }));
            foreach (var c in codes)
            {
                var text = new SelectableTextBlock { Text = c.Text, TextWrapping = TextWrapping.Wrap };
                AutomationProperties.SetName(text, "What the code says");
                var buttons = Ui.Row(Ui.Button("Copy", async () =>
                {
                    if (TopLevel.GetTopLevel(this)?.Clipboard is not { } board) return;
                    try
                    {
                        await board.SetTextAsync(c.Text);
                        Tell("Copied what the code says.");
                    }
                    // Another program can hold the clipboard.
                    catch (Exception e)
                    {
                        Log.Write($"ImageMacro could not copy a code: {e}");
                        Tell($"It could not be copied: {e.Message} Try again.", true);
                    }
                }));
                // Only web pages, because a code can have anything in it, and the address is seen above first.
                if (Uri.TryCreate(c.Text.Trim(), UriKind.Absolute, out var link) && link.Scheme is "http" or "https")
                    buttons.Children.Add(Ui.Button("Open the link", async () =>
                    {
                        if (TopLevel.GetTopLevel(this) is not { } top || !await top.Launcher.LaunchUriAsync(link!)) Tell("The link could not be opened.", true);
                    }, "Opens it in your web browser"));
                found.Children.Add(new Border { Background = Ui.Well, CornerRadius = new CornerRadius(6), Padding = new Thickness(10), Child = Ui.Column(Ui.Hint(c.Kind), text, buttons) });
            }
        }

        async Task Read(Func<Task<SKBitmap?>> from, string where, bool shows)
        {
            int mine = ++asked;
            (_view.Frames, found.IsEnabled) = ([], false);
            _view.InvalidateVisual();
            try
            {
                if (await from() is { } image)
                {
                    var codes = await Task.Run(() => CodeReader.Read(ToPicture(image)));
                    if (!open || mine != asked) return;
                    if (shows) _view.Frames = [.. codes.Select(c => SKRect.Create(c.Area.X, c.Area.Y, c.Area.Width, c.Area.Height))];
                    _view.InvalidateVisual();
                    Show(codes, where);
                }
            }
            catch (Exception e) when (e is InvalidOperationException or IOException or UnauthorizedAccessException) { if (open) Tell(e.Message, true); }
            catch (DllNotFoundException) { if (open) Tell("Codes can't be read on this computer.", true); }
            finally { found.IsEnabled = true; }
        }

        async Task<SKBitmap?> FromDisplay()
        {
            if (_model.Desktop == null) throw new InvalidOperationException("The screen can only be read in Windows.");
            return await ScreenPick.Area(this, _model) is var (_, p) ? FromScreen(p) : null;
        }

        async Task<SKBitmap?> FromFile()
        {
            if (TopLevel.GetTopLevel(this) is not { } top) return null;
            var files = await top.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions { Title = "Choose an image with a code", FileTypeFilter = [new("Images") { Patterns = ImageFiles.Reads }] });
            return files.Count > 0 && files[0].TryGetLocalPath() is { } path ? await Task.Run(() => ImageFiles.Open(path).Render()) : null;
        }

        Task<SKBitmap?> FromImage() => Task.Run(() => Image?.Render());

        var ways = Ui.Wrap(Ui.Button("From the screen", () => _ = Read(FromDisplay, "on the screen", false), "Draw a box around the code"), Ui.Button("From a file…", () => _ = Read(FromFile, "in the file", false)));
        if (Image != null) ways.Children.Insert(0, Ui.Button("From the open image", () => _ = Read(FromImage, "in the open image", true)));
        Panel("Read a code", "Close", () => true, Ui.Hint("Reads QR codes, barcodes and other codes. It is done on this computer, and nothing is sent anywhere."), ways, found);
        _closed = () => open = false;
        OpenCodes(AskScan, null);
        if (Image != null) _ = Read(FromImage, "in the open image", true);
    }
}
