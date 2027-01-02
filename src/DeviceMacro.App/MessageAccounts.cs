using Avalonia.Controls;
using Avalonia.Layout;
using DeviceMacro.Core;

namespace DeviceMacro.App;

/// <summary>Gives a channel of Discord a name and its webhook address.</summary>
sealed class ChannelWindow : Dialog
{
    readonly AppModel _model;
    readonly TextBox _name = Ui.Input("", "Such as My server", _ => { }), _address = Ui.Input("", "https://discord.com/api/webhooks/…", _ => { });
    readonly TextBlock _problem = Ui.Hint("");

    public string Called => (_name.Text ?? "").Trim();

    public ChannelWindow(AppModel model) : base("Add a Discord channel")
    {
        _model = model;
        foreach (var box in new[] { _name, _address }) (box.Width, box.HorizontalAlignment) = (460, HorizontalAlignment.Left);
        _address.PasswordChar = '•';
        Avalonia.Automation.AutomationProperties.SetName(_name, "Name");
        Avalonia.Automation.AutomationProperties.SetName(_address, "Webhook address");
        var how = Ui.Hint("In Discord, open the settings of the channel, and there Integrations > Webhooks. Make a new webhook and press Copy Webhook URL. You need the right to manage webhooks on that server.");
        var safe = Ui.Hint("Anyone who has the address can write to the channel, so it is kept encrypted on this computer, for your Windows user only. It does not go to backups or exported macros.");
        foreach (var h in new[] { how, safe }) h.MaxWidth = 460;
        SetBody(Ui.Column(Ui.Field("Name, as you call the channel here", _name), Ui.Field("Webhook address", _address), how, safe, _problem));
    }

    protected override bool Accept()
    {
        _problem.Text = Called.Length == 0 ? "Write a name for the channel." : !Messages.IsWebhook(_address.Text) ? "This is not the address of a webhook of Discord. It begins with https://discord.com/api/webhooks/" : "";
        if (_problem.Text.Length > 0) return false;
        string address = _address.Text!.Trim();
        _model.Connections.Change(s =>
        {
            s.Channels.RemoveAll(c => c.Name.Equals(Called, StringComparison.OrdinalIgnoreCase));
            s.Channels.Add(new() { Name = Called, Address = address });
        });
        return true;
    }
}

/// <summary>The person's own e-mail account, which macros send from.</summary>
sealed class MailWindow : Dialog
{
    readonly AppModel _model;
    readonly MailAccount _account;
    readonly TextBox _server;
    readonly TextBlock _problem = Ui.Hint("");

    public MailWindow(AppModel model) : base("E-mail account")
    {
        _model = model;
        _account = model.Connections.Get().Mail;
        static TextBox Named(TextBox box, string name, double width = 360)
        {
            (box.Width, box.HorizontalAlignment) = (width, HorizontalAlignment.Left);
            Avalonia.Automation.AutomationProperties.SetName(box, name);
            return box;
        }
        _server = Named(Ui.Input(_account.Server, "Such as smtp.gmail.com", v => _account.Server = v.Trim()), "Server");
        var address = Named(Ui.Input(_account.Address, "", v =>
        {
            _account.Address = v.Trim();
            if (Messages.ServerOf(_account.Address) is { } known) _server.Text = known;
        }), "E-mail address");
        var password = Named(Ui.Input(_account.Password, "", v => _account.Password = v), "App password");
        password.PasswordChar = '•';
        var port = Ui.Number(_account.Port, 1, 65535, 1, v => _account.Port = v);
        Avalonia.Automation.AutomationProperties.SetName(port, "Port");
        TextBlock Hint(string text)
        {
            var h = Ui.Hint(text);
            h.MaxWidth = 480;
            return h;
        }
        SetBody(Ui.Column(
            Ui.Field("E-mail address", address), Ui.Field("App password", password),
            Hint("Gmail, iCloud and Yahoo do not take your ordinary password here. Make an app password in the security settings of the account there. Outlook.com and Hotmail do not take passwords from programs any more, so use your own e-mail program with them."),
            Ui.Field("Server and port", Ui.Row(_server, port)), Hint("The server of common services comes by itself. The connection is encrypted (STARTTLS), and the port is usually 587."),
            Hint("The password is kept encrypted on this computer, for your Windows user only. It does not go to backups or exported macros."),
            Ui.Button("Remove the account", () =>
            {
                _model.Connections.Change(s => s.Mail = new());
                Close(true);
            }), _problem));
    }

    protected override bool Accept()
    {
        _problem.Text = !System.Net.Mail.MailAddress.TryCreate(_account.Address, out _) ? "Write your whole e-mail address." : _account.Password.Length == 0 ? "Write the app password." : _account.Server.Length == 0 ? "Write the server." : "";
        if (_problem.Text.Length > 0) return false;
        _model.Connections.Change(s => s.Mail = _account);
        return true;
    }
}

/// <summary>A picture that a macro shows, such as a QR code.</summary>
public sealed class PictureWindow : Dialog
{
    internal PictureWindow(Picture picture, string title) : base(title, false)
    {
        (Topmost, ShowInTaskbar, WindowStartupLocation) = (true, true, WindowStartupLocation.CenterScreen);
        SetBody(new Image { Source = ScreenPick.ToBitmap(picture), MaxWidth = 600, MaxHeight = 600, Stretch = Avalonia.Media.Stretch.Uniform, StretchDirection = Avalonia.Media.StretchDirection.DownOnly });
    }

    public static async Task Show(Picture picture, string title, CancellationToken stop)
    {
        var w = new PictureWindow(picture, title);
        var closed = new TaskCompletionSource();
        w.Closed += (_, _) => closed.TrySetResult();
        using var _ = stop.Register(() => Avalonia.Threading.Dispatcher.UIThread.Post(w.Close));
        w.Show();
        w.Activate();
        await closed.Task;
        stop.ThrowIfCancellationRequested();
    }
}
