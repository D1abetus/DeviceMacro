using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using DeviceMacro.App;
using DeviceMacro.Core;

namespace DeviceMacro.Tests;

/// <summary>The picture of every device that is drawn with lines to its buttons: each button has a place, and each place can be clicked and read.</summary>
public class DeviceLookTests
{
    public static IEnumerable<(string Name, MouseLook Look, string[] Ids)> All()
    {
        foreach (var m in G502X.Models) yield return (m.Name, G502XLook.Of(m), [.. m.Controls.Select(c => c.Id)]);
        foreach (var m in MxMaster4.Models) yield return (m.Name, MxLook.Of(m), [.. MxMaster4.Controls.Where(m.Has).Select(c => c.Id)]);
        foreach (var (name, c) in new[] { ("M705 M-R0009", Marathon.OfOld), ("M705 M-R0073", Marathon.OfNew) }) yield return (name, MarathonLook.Of(c), [.. c.Select(x => x.Id)]);
        foreach (var m in KeyMouse.Models) yield return (m.Name, PlainLook.Of(m), [.. m.Buttons.Select(b => b.Id)]);
        yield return (Naga.Name, NagaLook.Look, [.. Naga.Controls.Select(c => c.Id)]);
        yield return ("Scimitar", ScimitarLook.Look, [.. Scimitar.Controls.Select(c => c.Id)]);
        yield return ("K95 RGB", OldK95Look.Look, [.. OldK95.GKeys, .. OldK95.MKeys]);
        foreach (var m in Bragi.Models) yield return (m.Name, MacroKeysLook.Of(m), [.. m.Controls.Select(c => c.Id)]);
        yield return (BlackWidow.Name, MacroKeysLook.BlackWidow, [.. BlackWidow.Controls.Select(c => c.Id)]);
        yield return ("VIA", MacroKeysLook.Slots, [.. Via.Controls.Select(c => c.Id)]);
        yield return ("G915", LogiKeysLook.Look, LogiKeys.All.ToArray());
        yield return ("G915 X", LogiKeysXLook.Look, LogiKeys.NineKeys.ToArray());
        foreach (var (name, look, which) in new[] { ("Controller", ControllerLook.Look, Controllers.Names), ("Controller back", ControllerLook.Back, Controllers.Extras) }) yield return (name, look, [.. which.Select(n => n.Button.ToString())]);
        yield return ("Steam Controller 2015", ControllerLook.Steam2015, [.. ControllerLook.Steam2015.Buttons.Select(b => b.Id)]);
        foreach (var m in Sticks.Models)
        {
            var parts = StickLook.Of(m, 0);
            foreach (var (name, look) in parts) yield return ($"{m.Name} {name}", look, [.. look.Buttons.Select(b => b.Id)]);
            Assert.Equal([.. Enumerable.Range(1, m.Count).Select(n => $"B{n}"), .. m.Rest.Select(c => c.Id)], parts.SelectMany(p => p.Look.Spots.Select(s => s.Id)));
        }
    }

    static double ToLine(Point p, Point a, Point b)
    {
        Vector ab = b - a, ap = p - a;
        double along = Math.Clamp((ap.X * ab.X + ap.Y * ab.Y) / (ab.X * ab.X + ab.Y * ab.Y), 0, 1);
        return Point.Distance(p, a + ab * along);
    }

    static (Point From, Point To) LineOf(MouseSpot s) => s.Side switch
    {
        LabelSide.Left => (new(s.LabelX + 180, s.LineY), s.At),
        LabelSide.Right => (new(s.LabelX, s.LineY), s.At),
        _ => (new(Math.Clamp(s.At.X, s.LabelX, s.LabelX + 180), s.LineY), s.At)
    };

    [AvaloniaFact]
    public void EveryButtonHasItsPlaceInThePicture()
    {
        var wrong = new List<string>();
        foreach (var (name, look, ids) in All())
        {
            void Check(bool ok, string what) { if (!ok) wrong.Add($"{name}: {what}"); }
            var spots = look.Spots;
            Check(ids.Order().SequenceEqual(spots.Select(s => s.Id).Order()), $"buttons {string.Join(",", ids.Except(spots.Select(s => s.Id)))} without a place, places {string.Join(",", spots.Select(s => s.Id).Except(ids))} without a button");
            Rect Label(MouseSpot s) => new(s.LabelX, s.LineY - (s.Side == LabelSide.Top ? 34 : 20), 180, s.Side == LabelSide.Top ? 34 : 36);
            foreach (var s in spots)
            {
                Check(look.Buttons.Any(b => b.Id == s.Id && b.Name.Length > 0), $"{s.Id} has no name");
                Check(new Rect(0, 0, 1140, 436).Contains(Label(s)), $"the text of {s.Id} goes over the edge");
                Check(look.FromAbove.Concat(look.FromSide).Any(f => f.Fill != null && f.Shape.FillContains(s.At)), $"{s.Id} is beside the device");
                foreach (var o in spots.Where(o => o != s))
                {
                    Check(Point.Distance(s.At, o.At) >= 14, $"{s.Id} and {o.Id} are on top of each other");
                    Check(ToLine(o.At, LineOf(s).From, LineOf(s).To) >= 7, $"the line of {s.Id} goes over {o.Id}");
                    Check(!Label(s).Intersects(Label(o)), $"the texts of {s.Id} and {o.Id} overlap");
                }
            }
        }
        Assert.True(wrong.Count == 0, string.Join("\n", wrong));
    }

    [AvaloniaFact]
    public void EveryButtonCanBeClicked()
    {
        foreach (var (name, look, _) in All())
        {
            var view = new MouseView(look);
            var w = new Window { Width = 1140, Height = 436, Content = view };
            w.Show();
            UiTests.Shot(w, "look-" + name);
            string? clicked = null;
            view.Clicked += (id, _) => clicked = id;
            foreach (var s in look.Spots)
                // On the button itself, and on its text.
                foreach (var at in new[] { view.PointOf(s.Id), view.PointOf(s.Id) + (new Point(s.LabelX + 20, s.LineY - 8) - s.At) * (view.Bounds.Width / 1140) })
                {
                    clicked = null;
                    var p = view.TranslatePoint(at, w)!.Value;
                    w.MouseMove(p);
                    w.MouseDown(p, Avalonia.Input.MouseButton.Left);
                    w.MouseUp(p, Avalonia.Input.MouseButton.Left);
                    Dispatcher.UIThread.RunJobs();
                    Assert.True(clicked == s.Id, $"{name}: {s.Id} was clicked at {at}, and {clicked ?? "nothing"} answered");
                }
            w.Close();
        }
    }
}
