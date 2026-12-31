using Avalonia.Controls;
using Avalonia.Media;
using DeviceMacro.Core;

namespace DeviceMacro.App;

/// <summary>What a pad sends to music programs from the Launchpad's own memory.</summary>
public sealed class MidiWindow : Dialog
{
    public PadMidi Midi { get; private set; }

    public MidiWindow(PadMidi start, string pad) : base($"{pad}: {MacroText.MidiKinds.First(k => k.Value == start.Kind).Name}")
    {
        Midi = start;
        Draw();
    }

    void Set(PadMidi now, bool redraw = false)
    {
        Midi = now;
        if (redraw) Draw();
    }

    void Draw()
    {
        var m = Midi;
        var all = new List<Control>();
        if (m.Kind == MidiKind.Note)
            all.Add(Ui.Field("Note", Ui.Choice(Enumerable.Range(0, 128).Select(n => ($"{PadMidi.NoteName(n)} ({n})", n)), m.Number, v => Set(Midi with { Number = v }))));
        else
            all.Add(Ui.Field(m.Kind == MidiKind.Program ? "Program" : "Controller (CC)", Ui.Number(m.Number, 0, 127, 1, v => Set(Midi with { Number = v }))));
        all.Add(Ui.Field("Channel", Ui.Choice([("The Launchpad's own", 0), .. Enumerable.Range(1, 16).Select(c => ($"{c}", c))], m.Channel, v => Set(Midi with { Channel = v }))));
        if (m.Kind is MidiKind.Note or MidiKind.Control)
        {
            List<(string, MidiWay)> ways = [("While held", MidiWay.Momentary), ("Press for on, press for off", MidiWay.Toggle)];
            if (m.Kind == MidiKind.Control) ways.Add(("The same value on every press", MidiWay.Trigger));
            all.Add(Ui.Field("How it works", Ui.Choice(ways, m.Way, v => Set(Midi with { Way = v }, true))));
        }
        if (m.Kind == MidiKind.Control)
        {
            var on = Ui.Field(m.Way == MidiWay.Trigger ? "Value" : "Value when on", Ui.Number(m.On, 0, 127, 1, v => Set(Midi with { On = v })));
            all.Add(m.Way == MidiWay.Trigger ? on : Ui.Row(on, Ui.Field("Value when off", Ui.Number(m.Off, 0, 127, 1, v => Set(Midi with { Off = v })))));
        }
        if (m.Kind == MidiKind.Fader)
        {
            all.Add(Ui.Field("Takes", Ui.Choice([("The whole column of this pad", true), ("The whole row of this pad", false)], m.Upright, v => Set(Midi with { Upright = v }))));
            all.Add(Ui.Field("Lights", Ui.Choice([("From the low end", false), ("From the middle", true)], m.Centered, v => Set(Midi with { Centered = v }))));
        }
        all.Add(Ui.Hint("For music programs. It works from the Launchpad's own memory after Save to Launchpad, while DeviceMacro does not use the Launchpad. Until then the pad does nothing."));
        var body = Ui.Column([.. all]);
        body.Width = 380;
        // Number boxes would go to the middle of the window.
        foreach (var f in all.OfType<StackPanel>())
            foreach (var n in f.Children.OfType<NumericUpDown>()) n.HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Left;
        SetBody(body);
    }
}

/// <summary>Chooses where a page of pads is saved in the Launchpad, and tells what is saved and what is not.</summary>
public sealed class SavePadsWindow : Dialog
{
    /// <summary>True when the old content is put back instead.</summary>
    public bool PutBack { get; private set; }

    public SavePadsWindow(AppModel model, LaunchpadModel launchpad, PadPage page, IReadOnlyDictionary<string, ButtonAction> buttons, string backups) : base("Save to Launchpad", ok: "Save")
    {
        var config = model.Config;
        config.PadSlot = Math.Clamp(config.PadSlot, 0, launchpad.MemorySlots.Count - 1);
        var plan = PadMode.Build(launchpad, page, buttons, config.PadPressed);
        var back = Ui.Button("Put back the old one", () => { PutBack = true; Close(true); }, "Puts back what that place had before DeviceMacro replaced it");
        void ShowBack() => back.IsEnabled = PadMemory.LastCopy(backups, config.PadSlot) != null;
        ShowBack();
        var slot = Ui.Choice(launchpad.MemorySlots.Select((n, i) => (n, i)), config.PadSlot, v =>
        {
            config.PadSlot = v;
            model.Touch();
            ShowBack();
        });
        var pressed = Ui.PickColor(config.PadPressed, v =>
        {
            config.PadPressed = v;
            model.Touch();
        });
        OkButton.IsEnabled = plan.Saved.Count > 0;

        var all = new List<Control>
        {
            new TextBlock
            {
                Text = plan.Saved.Count == 0 ? "No pad on this page has a function that can be saved." : $"{AppModel.Count(plan.Saved.Count, "pad")} of the page \"{page.Name}\" will be saved.",
                FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap
            },
            Ui.Hint("Only a key, a shortcut with Ctrl, Shift or Alt, and MIDI can be saved. All other pads will be dark there."),
            Ui.Row(Ui.Field("Place on the Launchpad", slot), Ui.Field("Color of a pressed pad", pressed)),
            back
        };
        if (plan.Left.Count > 0)
        {
            var list = Ui.Column([.. plan.Left.Select(l => (Control)new TextBlock { Text = $"{l.Pad.Name}: {l.Why}", FontSize = 13, TextWrapping = TextWrapping.Wrap })]);
            list.Spacing = 3;
            all.Add(Ui.Field("Not saved", new ScrollViewer { Content = list, MaxHeight = 150 }));
        }
        all.Add(Ui.Hint("Saving replaces everything in that place. It is copied to this computer first. The memory has 128 colors, so each pad gets the nearest one, without effects."));
        all.Add(Ui.Hint("The saved pads work while DeviceMacro is closed or the Launchpad is disabled here."));
        var body = Ui.Column([.. all]);
        body.Width = 460;
        SetBody(body);
    }
}

/// <summary>Asks whether to go on when the old content can't be copied.</summary>
public sealed class NoCopyWindow : Dialog
{
    public NoCopyWindow(string place) : base("Save without a copy?", ok: "Save without a copy")
    {
        OkButton.IsDefault = false;
        SetBody(new TextBlock
        {
            Text = $"The Launchpad did not tell what it has in {place}, so no copy could be made and nothing was changed.\n\nIf you go on, DeviceMacro can't put the old content back. Novation Components can load the factory content.",
            TextWrapping = TextWrapping.Wrap, MaxWidth = 440
        });
    }
}
