using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;
using DeviceMacro.Core;
using static DeviceMacro.App.MouseLook;

namespace DeviceMacro.App;

/// <summary>A simple picture for mice that have no picture of their own: from above, and the left side or the underside.</summary>
public static class PlainLook
{
    static readonly Rect Area = new(270, 45, 196, 388);
    static readonly (string Place, Point At, LabelSide Side, double LineY, double LabelX)[] Above =
    [
        ("Left", new(318, 110), LabelSide.Left, 56, 40), ("DpiUp", new(300, 92), LabelSide.Left, 112, 40), ("DpiDown", new(298, 132), LabelSide.Left, 168, 40),
        ("TiltLeft", new(351, 122), LabelSide.Left, 224, 40), ("Middle", new(368, 122), LabelSide.Right, 56, 480), ("Right", new(418, 110), LabelSide.Right, 112, 480),
        ("TiltRight", new(385, 122), LabelSide.Right, 168, 480), ("WheelMode", new(368, 186), LabelSide.Right, 224, 480), ("DpiCycle", new(368, 214), LabelSide.Right, 280, 480), ("Top", new(368, 214), LabelSide.Right, 280, 480)
    ];
    static readonly (string Place, Point At, double LineY)[] Side =
    [
        ("DpiShift", new(960, 132), 90), ("Clutch", new(960, 132), 90), ("Forward", new(1000, 162), 162), ("Back", new(1008, 226), 226)
    ],
    // The Aerox 5 and Rival 5 have one button in front of the thumb, and a rocker above the two usual ones.
    SideOfFive = [("Extra3", new(1040, 116), 44), ("Extra2", new(1020, 130), 92), ("Extra1", new(956, 142), 140), ("Forward", new(1002, 168), 190), ("Back", new(1008, 226), 238)];

    static MouseShape Round(Point at) => new(Ellipse(at.X, at.Y, 11, 11), Small, Edge);

    static MouseLook Make(IReadOnlyList<(DeviceButton Button, string Place)> all)
    {
        List<MouseSpot> spots = [];
        List<MouseShape> above = [.. SymmetricLook.PlainBody], side = [];
        bool hasSix = all.Any(b => b.Place == "SideA"), isFive = all.Any(b => b.Place == "Extra1"), hasUnder = all.Any(b => b.Place == "Bottom") && !all.Any(b => b.Place == "Clutch");
        side.AddRange(hasUnder ? SymmetricLook.Underside.Take(4) : hasSix ? SymmetricLook.G900Side.Take(3) : SymmetricLook.G900Side);
        foreach (var (button, place) in all)
        {
            if (Above.FirstOrDefault(a => a.Place == place) is { Place: not null } a)
            {
                spots.Add(new(button.Id, a.At, a.Side, a.LineY, a.LabelX));
                if (place is not ("Left" or "Right" or "Middle" or "TiltLeft" or "TiltRight")) above.Add(Round(a.At));
            }
            else if (place == "Bottom" && !hasUnder) spots.Add(new(button.Id, new(368, 380), LabelSide.Left, 380, 40));
            else if (place == "Bottom")
            {
                spots.Add(new(button.Id, new(1044, 280), LabelSide.Left, 150, 716));
                side.Add(Round(new(1044, 280)));
            }
            else if (hasUnder && place is "Forward" or "Back") spots.Add(new(button.Id, new(282, place == "Back" ? 211 : 159), LabelSide.Left, place == "Back" ? 280 : 224, 40));
            else if (hasSix && (place.StartsWith("Side") || place is "Forward" or "Back"))
            {
                // Two columns on the side. The labels are in the same order as the lines come from it.
                int i = place switch { "Forward" => 0, "Back" => 1, _ => place[^1] - 'A' + 2 };
                var at = new Point(980 + i % 2 * 40, 130 + i / 2 * 54);
                // On the second row the one further away comes first, so that its line does not go over the other.
                spots.Add(new(button.Id, at, LabelSide.Left, 48 + (i is 2 or 3 ? 5 - i : i) * 48, 716));
                side.Add(Round(at));
            }
            else
            {
                var s = (isFive ? SideOfFive : Side).First(s => s.Place == place);
                spots.Add(new(button.Id, s.At, LabelSide.Left, s.LineY, 716));
                if (place is not ("Forward" or "Back")) side.Add(Round(s.At));
            }
        }
        if (hasUnder) above.AddRange(SymmetricLook.LeftButtons);
        return new([.. all.Select(b => b.Button)], spots, above, side, SymmetricLook.Grooves, Area);
    }

    /// <summary>For the Naga, which has twelve buttons on its side.</summary>
    static MouseLook Twelve(KeyMouseModel model) => ScimitarLook.Look with
    {
        Buttons = [.. model.Buttons.Select(ButtonOf)],
        Spots = [.. ScimitarLook.Look.Spots.Where(s => s.Id.StartsWith("Side")).Select(s => s with { Id = model.Buttons.First(b => b.Place == s.Id).Id })]
    };

    static DeviceButton ButtonOf(KeyMouseButton b) => new(b.Id, b.Name, b.Default);
    static readonly System.Collections.Concurrent.ConcurrentDictionary<string, MouseLook> Made = new();

    public static MouseLook Of(G502Model model) => Made.GetOrAdd(model.Name, _ => Make([.. model.Controls.Select(c => (new DeviceButton(c.Id, c.Name, c.Default), c.Id))]));
    public static MouseLook Of(KeyMouseModel model) => Made.GetOrAdd(model.Name, _ => model.Buttons.Any(b => b.Place == "Side1") ? Twelve(model) : Make([.. model.Buttons.Select(b => (ButtonOf(b), b.Place))]));
}

/// <summary>The tab of a Razer, SteelSeries or ASUS mouse whose buttons send keys to this app.</summary>
public sealed class KeyMousePage : PicturePage
{
    readonly KeyMouseSession _session;
    readonly TextBlock _hint = Ui.Hint("");
    readonly Button _store;

    public override ActionPanel Buttons { get; }
    public override MouseView View { get; }
    public override string Title => _session.Model.Name;
    public override DeviceIcon Icon { get; }
    public override IDeviceSession Session => _session;
    /// <summary>All of them while none is connected.</summary>
    public override IReadOnlyList<SupportedModel> Models => [.. KeyMouse.Models.Select(m => new SupportedModel(m.Name, Support, m == _session.Model))];

    public KeyMousePage(AppModel model, KeyMouseSession session)
    {
        _session = session;
        var look = PlainLook.Of(session.Model);
        (View, Icon) = (new(look), new MouseIcon(look));
        View.Describe = id => MacroText.Describe(model.Config, DeviceIds.KeyMouse, id, KeyMouse.Find(id).Default);
        Buttons = new ActionPanel(model, DeviceIds.KeyMouse, id => KeyMouse.Find(id) is var b ? new(b.Id, b.Name, b.Default) : null!, look.Buttons[0].Id) { IsVisible = false };
        _store = Ui.Button("Store the buttons on the mouse", () => Ui.Confirm(_store!,
            "This stores a key from F13 to F24 on each button that has something set here, in the mouse's own memory. What the button had is copied first, and comes back when you set it to Default and press this again. While DeviceMacro is not running, those buttons do nothing. Quit Razer Synapse first.",
            "Store", session.Store));
        _hint.MaxWidth = 760;
        var top = Ui.Row(_store, _hint);
        var grid = new Grid { RowDefinitions = new("Auto,*"), RowSpacing = 10, Children = { top, View } };
        Grid.SetRow(View, 1);
        Fill(model, grid);
        session.StatusChanged += _ => Dispatcher.UIThread.Post(Load);
        session.Changed += () => Dispatcher.UIThread.Post(ShowState);
        session.ButtonPressed += Life.Press;
        session.ButtonPressed += JumpTo;
        Load();
    }

    void Load()
    {
        var look = PlainLook.Of(_session.Model);
        View.Show(look);
        ((MouseIcon)Icon).Show(look);
        // The chosen button can be one of the mouse that was here before.
        if (look.Buttons.All(b => b.Id != Buttons.Button)) Buttons.Pick(View.Selected);
        ShowState();
    }

    void ShowState()
    {
        bool stored = _session.Model.IsStored, needs = _session.NeedsStoring;
        _store.IsVisible = stored && _session.Status.Connected && _session.CanSet && (needs || _session.IsBusy);
        _store.IsEnabled = !_session.IsBusy;
        _hint.Text = !_session.Status.Connected ? "The buttons work when the mouse is connected."
            : !_session.CanSet ? "This mouse does not let programs change its buttons, so they can't have macros."
            : _session.IsBusy ? "Writing to the mouse."
            : needs ? "The mouse does not have these buttons yet. Press the button to store them, and then they start working."
            : stored ? "Click a button to choose what it does. The left and right button stay as they are."
            : _session.Model.Way == KeyMouseWay.SteelSeries ? "Click a button to choose what it does. While something is set, the other buttons have the maker's own functions. The mouse's memory is not changed."
            : "Click a button to choose what it does. The mouse's memory is not changed.";
    }

    public override void Reload()
    {
        base.Reload();
        ShowState();
    }
}
