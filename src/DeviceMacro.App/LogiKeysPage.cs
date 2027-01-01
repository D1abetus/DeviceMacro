using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;
using DeviceMacro.Core;
using static DeviceMacro.App.MouseLook;

namespace DeviceMacro.App;

/// <summary>How the G915, G913 and G815 look: G-keys down the left side and M-keys above them.</summary>
public static class LogiKeysLook
{
    static readonly Point FirstG = new(316, 196), FirstM = new(368, 146);
    const double GStep = 42, MStep = 42;

    static IEnumerable<MouseShape> Keys()
    {
        yield return new(R(286, 118, 800, 290, 14), Shell, Edge);
        for (int i = 0; i < LogiKeys.GKeys.Length; i++) yield return new(R(FirstG.X - 16, FirstG.Y - 16 + i * GStep, 32, 32, 5), Small, Edge);
        for (int i = 0; i < LogiKeys.MKeys.Length + 1; i++) yield return new(R(FirstM.X - 16 + i * MStep, FirstM.Y - 9, 32, 18, 4), Small, Edge);
        // The volume roller, then the ordinary keys, which are only for show.
        yield return new(R(980, 134, 84, 24, 8), Wheel, Edge);
        for (int row = 0; row < 5; row++)
            for (int i = 0; i < 20; i++)
            {
                double x = 352 + i * 36, y = 180 + row * GStep;
                if (row == 4 && i is > 3 and < 9) continue;
                yield return new(R(x, y, 31, 32, 4), Cap, null);
            }
        yield return new(R(352 + 4 * 36, 180 + 4 * GStep, 5 * 36 - 5, 32, 4), Cap, null);
    }

    static IEnumerable<MouseSpot> Spots()
    {
        for (int i = 0; i < LogiKeys.GKeys.Length; i++) yield return new(LogiKeys.GKeys[i], new(FirstG.X, FirstG.Y + i * GStep), LabelSide.Left, 150 + i * 58, 40);
        string[] top = [.. LogiKeys.MKeys, LogiKeys.Record];
        for (int i = 0; i < top.Length; i++) yield return new(top[i], new(FirstM.X + i * MStep, FirstM.Y), LabelSide.Top, 60, 290 + i * 200);
    }

    public static readonly MouseLook Look = new([.. LogiKeys.All.Select(id => new DeviceButton(id, id == LogiKeys.Record ? "MR key" : $"{id} key", "Nothing"))], [.. Spots()], [.. Keys()], [], [], new Rect(286, 118, 800, 290));
}

/// <summary>How the G915 X looks: G1 to G5 down the left side and G6 to G9 above the F-keys.</summary>
public static class LogiKeysXLook
{
    static Point At(int i) => i < 5 ? new(316, 196 + i * 42) : new(368 + (i - 5) * 42, 146);

    public static readonly MouseLook Look = LogiKeysLook.Look with
    {
        Buttons = [.. LogiKeys.NineKeys.Select((id, i) => new DeviceButton(id, $"{id} key", $"F{13 + i}"))],
        Spots = [.. LogiKeys.NineKeys.Select((id, i) => i < 5 ? new MouseSpot(id, At(i), LabelSide.Left, 150 + i * 58, 40) : new MouseSpot(id, At(i), LabelSide.Top, 60, 290 + (i - 5) * 200))]
    };

    public static MouseLook Of(LogiKeysModel model) => model.TypesOwn ? Look : LogiKeysLook.Look;
}

/// <summary>The tab of a G915, G913, G815 or one of their X models.</summary>
public sealed class LogiKeysPage : PicturePage
{
    readonly AppModel _model;
    readonly LogiKeysSession _session;

    public override ActionPanel Buttons { get; }
    public override MouseView View { get; } = new(LogiKeysLook.Look);
    public OrdinaryKeys Keys { get; }
    readonly SectionBar<bool> _bar;
    readonly Border _place = new();
    readonly TextBlock _hint = Ui.Hint("");
    public override Control Sections => _bar;
    protected override (string, string) Words => ("this keyboard", "key");
    protected override ButtonLabel? LabelOf(string id) => KeyMap.IsKey(id) ? ButtonLabel.OfKey(id) : base.LabelOf(id);

    public override string Title => _model.TitleFor(_session.Device, _session.Model.Name);
    public override DeviceIcon Icon { get; } = new KeyboardIcon("#3D9BE9");
    public override IDeviceSession Session => _session;

    public LogiKeysPage(AppModel model, LogiKeysSession session)
    {
        (_model, _session) = (model, session);
        DeviceButton Find(string id) => KeyMap.IsKey(id) ? OrdinaryKeys.Button(id) : LogiKeysXLook.Of(session.Model).Buttons.FirstOrDefault(b => b.Id == id) ?? new(id, $"{id} key", "Nothing");
        View.Describe = id => (id[0] == 'M' ? $"{id}: " : "") + MacroText.Describe(model.Config, session.Device, id, Find(id).Default);
        Buttons = new ActionPanel(model, session.Device, Find, "G1") { IsVisible = false };
        Keys = new(model, session.Device, Buttons, BoxPage.EveryKeyboard);
        _bar = new(Show, ("G-keys", false), ("All keys", true));
        var hint = _hint;
        hint.MaxWidth = 900;
        hint.HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Left;
        hint.MinHeight = 24;
        hint.Margin = new(0, 0, 0, 10);
        var grid = new Grid { RowDefinitions = new("Auto,*"), Children = { hint, _place } };
        Grid.SetRow(_place, 1);
        Fill(model, grid, Keys);
        session.ButtonPressed += Life.Press;
        session.ButtonPressed += JumpTo;
        session.StatusChanged += _ => Dispatcher.UIThread.Post(ShowModel);
        ShowModel();
        Show(false);
    }

    /// <summary>Shows the ordinary keys, or the G-keys and M-keys.</summary>
    public void Show(bool keys)
    {
        Buttons.StopCapture();
        _bar.Mark(keys);
        _hint.IsVisible = !keys;
        _place.Child = keys ? Keys : View;
    }

    protected override void Reveal(string id)
    {
        bool key = KeyMap.IsKey(id);
        Show(key);
        Buttons.Pick(id);
        if (key) Keys.View.Select([id]);
        else View.Select(id);
    }

    void ShowModel()
    {
        View.Show(LogiKeysXLook.Of(_session.Model));
        _hint.Text = _session.Model.TypesOwn
            ? "Click a G-key to choose what it does. One with nothing set goes on typing its own key, from F13 to F21. Put the G-keys back to their first setting in G HUB if they type something else."
            : "Click a G-key or M-key to choose what it does. When one of them is set here, the others stop doing what is stored in the keyboard.";
        Buttons.Reload();
    }
}
