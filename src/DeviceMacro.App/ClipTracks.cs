using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using DeviceMacro.Core;

namespace DeviceMacro.App;

/// <summary>Several tracks under each other, such as speech and music. One of them is chosen, and everything else on the page is for that one.</summary>
public sealed partial class ClipPart
{
    /// <summary>More would not fit in the window.</summary>
    const int MostTracks = 6;

    /// <summary>A track that is not the chosen one.</summary>
    internal sealed record Lane(TrackMix Mix, SoundData Sound, SoundPeaks Peaks, IReadOnlyList<SoundLabel> Labels, Shape? Shape = null);

    static Lane OwnLane(Doc d) => new(d.Mix, d.Sound, d.Peaks, d.Labels, d.Shape);

    /// <summary>All tracks from the top down.</summary>
    static IReadOnlyList<Lane> LanesOf(Doc d) => [.. d.Others.Take(d.Place), OwnLane(d), .. d.Others.Skip(d.Place)];

    static Doc WithLanes(Doc d, IReadOnlyList<Lane> all, int chosen)
    {
        var own = all[chosen];
        return d with { Mix = own.Mix, Sound = own.Sound, Peaks = own.Peaks, Labels = own.Labels, Shape = own.Shape, Place = chosen, Others = [.. all.Where((_, i) => i != chosen)] };
    }

    static List<SoundTrack> TracksOf(Doc d) => [.. LanesOf(d).Select(l => new SoundTrack(l.Mix, l.Sound, l.Labels))];
    static int WholeLength(Doc d) => d.Others.Select(o => o.Sound.Length).Append(d.Sound.Length).Max();

    /// <summary>What is heard: the sound itself, or the tracks together.</summary>
    static SoundData Together(Doc d, int from = 0, int? to = null) =>
        d.Others.Count > 0 ? TrackMixer.Mix(TracksOf(d), d.Duck, from, to) : from == 0 && (to == null || to == d.Sound.Length) ? d.Sound : SoundEdit.Keep(d.Sound, from, to ?? d.Sound.Length);

    static IReadOnlyList<SoundLabel> AllLabels(Doc d) => d.Others.Count == 0 ? d.Labels : [.. LanesOf(d).SelectMany(l => l.Labels).OrderBy(l => l.From)];

    static bool Same(Doc a, Doc b) => a.Sound == b.Sound && a.Tags == b.Tags && a.Labels.SequenceEqual(b.Labels) && (a.Mix, a.Place, a.Duck) == (b.Mix, b.Place, b.Duck) && a.Others.SequenceEqual(b.Others);

    public int TrackCount => _doc == null ? 0 : _doc.Others.Count + 1;
    internal IReadOnlyList<SoundTrack> Tracks => _doc is { } d ? TracksOf(d) : [];
    internal double DuckNow => _doc?.Duck ?? TrackMixer.UsualDuck;

    // --- what shows --------------------------------------------------------------------

    readonly Grid _lanes = new() { RowSpacing = 6, ColumnSpacing = 8 };
    /// <summary>The curves of the tracks that are not chosen.</summary>
    readonly List<WaveView> _still = [];
    (Doc? Of, IReadOnlyList<Lane> All)? _lanesShown;
    bool _following;

    IEnumerable<WaveView> Views => _still.Prepend(_view);

    /// <summary>Shows where the playing is, on all tracks.</summary>
    void Heard(double? at)
    {
        foreach (var v in Views) v.Playing = at;
    }

    void HeardFrom(int at)
    {
        foreach (var v in Views) v.PlayedFrom = at;
    }

    void Follow(WaveView from)
    {
        if (_following || _still.Count == 0) return;
        _following = true;
        foreach (var v in Views) if (v != from) v.Look(from.First, from.Shown);
        _following = false;
    }

    /// <summary>Puts the tracks under each other. With only one, the page is the same as without tracks.</summary>
    void ShowLanes()
    {
        var d = _doc;
        IReadOnlyList<Lane> all = d == null ? [] : LanesOf(d);
        foreach (var v in Views) v.Room = d == null || all.Count < 2 ? 0 : WholeLength(d);
        _view.CrossTip = all.Count > 1 ? "Removes this track. Undo brings it back." : "Removes this sound. Changes that are not saved are asked about first.";
        // The sliders must not be made again while they are dragged.
        if (_lanesShown is var (of, shown) && shown.Count == all.Count && of?.Place == d?.Place && shown.SequenceEqual(all)) return;
        bool same = _lanesShown is var (_, was) && was.Count == all.Count && _lanesShown.Value.Of?.Place == d?.Place && all.Count > 1 && was.Zip(all).All(p => p.First.Mix == p.Second.Mix);
        _lanesShown = (d, all);
        if (same)
        {
            // Only a sound has changed.
            foreach (var (v, lane) in _still.Zip(d!.Others)) ShowStill(v, lane);
            return;
        }
        _lanes.Children.Clear();
        _lanes.RowDefinitions.Clear();
        _lanes.ColumnDefinitions.Clear();
        _still.Clear();
        if (all.Count < 2)
        {
            _view.MinHeight = 120;
            Grid.SetColumn(_view, 0);
            Grid.SetRow(_view, 0);
            _lanes.Children.Add(_view);
            return;
        }
        _lanes.ColumnDefinitions = new("200,*");
        foreach (var (i, lane) in all.Index())
        {
            _lanes.RowDefinitions.Add(new(GridLength.Star));
            var view = i == d!.Place ? _view : Still(i, lane);
            view.MinHeight = 84;
            var head = Head(i, lane, i == d.Place);
            Grid.SetRow(head, i);
            Grid.SetRow(view, i);
            Grid.SetColumn(view, 1);
            _lanes.Children.AddRange([head, view]);
        }
    }

    void ShowStill(WaveView v, Lane lane)
    {
        v.Show(lane.Sound, lane.Peaks, 0, 0, false);
        v.Labels = lane.Labels;
        v.Title = lane.Mix.Name;
        v.Look(_view.First, _view.Shown);
    }

    WaveView Still(int place, Lane lane)
    {
        var v = new WaveView { Still = true, ShowClipping = _view.ShowClipping, ShowSpectrum = _view.ShowSpectrum, Room = _view.Room, Opacity = 0.85 };
        ToolTip.SetTip(v, "Click to edit this track");
        _still.Add(v);
        ShowStill(v, lane);
        v.ViewChanged += () => Follow(v);
        // Chosen and then the cursor is where it was clicked.
        v.AddHandler(PointerPressedEvent, (_, e) =>
        {
            e.Handled = true;
            int at = v.SampleAt(e.GetPosition(v).X);
            Dispatcher.UIThread.Post(() => { if (Choose(place)) _view.Select(at, at); });
        }, RoutingStrategies.Tunnel);
        return v;
    }

    /// <summary>The name, the volume and the other choices of a track, on the left of its curve.</summary>
    Border Head(int place, Lane lane, bool chosen)
    {
        var name = new TextBlock { Text = lane.Mix.Name, FontWeight = FontWeight.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
        ToolTip.SetTip(name, lane.Mix.Name);
        var more = Ui.More($"More about track {place + 1}", () =>
        [
            ("Rename…", () => { if (Choose(place)) AskTrackName(); }, true, null),
            ("Starts at…", () => { if (Choose(place)) AskStart(); }, true, "Moves the whole track later or earlier"),
            null,
            ("Remove the track", () => RemoveTrack(place), true, "Undo brings it back")
        ]);
        more.Padding = new(8, 1);
        string Loud(double db) => $"{db.ToString("+0;-0;0", CultureInfo.InvariantCulture)} dB";
        var number = new TextBlock { Text = Loud(lane.Mix.Decibels), Width = 44, FontSize = 12, VerticalAlignment = VerticalAlignment.Center, TextAlignment = TextAlignment.Right };
        var slider = new Slider { Minimum = TrackMix.Least, Maximum = TrackMix.Most, Value = lane.Mix.Decibels, TickFrequency = 1, IsSnapToTickEnabled = true, Margin = new(0, -20), VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetName(slider, $"Volume of track {place + 1}");
        ToolTip.SetTip(slider, "How loud this track is with the others");
        // One drag is one step for Undo.
        var wait = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(350) };
        wait.Tick += (_, _) =>
        {
            wait.Stop();
            ChangeMix(place, m => m with { Decibels = Math.Round(slider.Value) });
        };
        slider.ValueChanged += (_, e) =>
        {
            number.Text = Loud(Math.Round(e.NewValue));
            wait.Stop();
            wait.Start();
        };
        slider.DetachedFromVisualTree += (_, _) => wait.Stop();
        CheckBox Check(string text, bool on, string tip, Func<TrackMix, bool, TrackMix> set)
        {
            var box = new CheckBox { Content = new TextBlock { Text = text, FontSize = 12 }, IsChecked = on, MinHeight = 24, Padding = new(6, 0, 0, 0) };
            AutomationProperties.SetName(box, $"{text}, track {place + 1}");
            ToolTip.SetTip(box, tip);
            box.IsCheckedChanged += (_, _) => ChangeMix(place, m => set(m, box.IsChecked == true));
            return box;
        }
        var quieter = Check("Quieter under speech", lane.Mix.Quieter, "For music: it gets quieter by itself while the other tracks are heard, and comes back after them. Track > How much quieter changes by how much.", (m, on) => m with { Quieter = on });
        var mute = Check("Mute", lane.Mix.Muted, "This track is not heard or exported", (m, on) => m with { Muted = on });
        var body = new StackPanel { Spacing = 1, Children = { new DockPanel { Children = { Docked(more, Dock.Right), name } }, new DockPanel { Children = { Docked(number, Dock.Right), new Panel { Height = 28, ClipToBounds = true, Children = { slider } } } }, quieter, mute } };
        var head = new Border { Background = Ui.Well, CornerRadius = new(6), Padding = new Thickness(10, 6, 8, 6), BorderThickness = new(2), BorderBrush = chosen ? Ui.DarkAccent : Brushes.Transparent, Child = new ScrollViewer { Content = body, VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto } };
        AutomationProperties.SetName(head, $"Track {place + 1}: {lane.Mix.Name}");
        name.PointerPressed += (_, _) => Dispatcher.UIThread.Post(() => Choose(place));
        return head;
    }

    // --- what is done with them --------------------------------------------------------

    /// <summary>Edits are for the chosen track. Choosing one is not an edit.</summary>
    internal bool Choose(int place)
    {
        if (_doc is not { } d || place >= d.Others.Count + 1) return false;
        if (place == d.Place) return true;
        if (_busy || _recording) return false;
        var (first, shown) = (_view.First, _view.Shown);
        _playing?.Cancel();
        EndPause();
        _doc = WithLanes(d, LanesOf(d), place);
        ShowDoc(false);
        _view.Look(first, shown);
        ShowButtons();
        return true;
    }

    void ChangeMix(int place, Func<TrackMix, TrackMix> change)
    {
        if (_doc is not { } d || _busy || _recording || place > d.Others.Count) return;
        var all = LanesOf(d).ToList();
        var mix = change(all[place].Mix);
        if (mix == all[place].Mix) return;
        all[place] = all[place] with { Mix = mix };
        Set(WithLanes(d, all, d.Place) with { Saved = false });
        // The sliders and boxes show it already.
        if (mix.Name == d.Mix.Name || place != d.Place) _lanesShown = (_doc, all);
        ShowDoc(false, _view.From, _view.To);
    }

    void AskTrackName()
    {
        if (_doc is not { } d) return;
        int place = d.Place;
        Ui.AskName(_view, d.Mix.Name, text => { if (!string.IsNullOrWhiteSpace(text)) ChangeMix(place, m => m with { Name = text.Trim() }); });
    }

    /// <summary>Puts a sound on a track of its own under the others.</summary>
    /// <param name="at">Where it starts. There is silence before it.</param>
    async Task<bool> AddTracks(IReadOnlyList<(string Name, Func<SoundData> Load)> sounds, int at = 0)
    {
        if (_doc is not { Sound.Length: > 0 } d || sounds.Count == 0) return false;
        if (d.Others.Count + 1 + sounds.Count > MostTracks)
        {
            Tell($"There can be {MostTracks} tracks.", true);
            return false;
        }
        if (!await Work(sounds.Count == 1 ? $"Adding {sounds[0].Name}" : $"Adding {sounds.Count} tracks", async () =>
        {
            var made = await Task.Run(() => sounds.Select(s =>
            {
                var sound = SoundFiles.ToRate(s.Load(), d.Sound.Rate);
                if (SoundData.TooLong((long)sound.Length + at, sound.Channels.Length, sound.Rate)) throw new InvalidOperationException($"A sound can be {SoundData.LongestMinutes(sound.Channels.Length)} minutes long.");
                if (at > 0) sound = SoundEdit.Replace(sound, 0, 0, new([new float[at]], sound.Rate));
                return new Lane(new(s.Name), sound, new(sound), []);
            }).ToList());
            var all = LanesOf(d).ToList();
            // The first one gets the name of the sound, because now there is something to tell it from.
            if (all.Count == 1) all[0] = all[0] with { Mix = all[0].Mix with { Name = d.Name } };
            all.AddRange(made);
            Set(WithLanes(d, all, all.Count - 1) with { Saved = false });
            ShowDoc(true, at, at);
        })) return false;
        if (_tell.Text != TooLoud) Tell("Both are heard together. Tick \"Quieter under speech\" on the music, and it gets quieter by itself while the other track speaks.");
        return true;
    }

    async Task PickTracks() => await AddTrackFiles(await Pick("Add tracks", true));

    internal Task<bool> AddTrackFiles(IReadOnlyList<string> files) => AddTracks([.. files.Select(f => (Path.GetFileNameWithoutExtension(f), (Func<SoundData>)(() => SoundFiles.Load(f))))]);

    /// <summary>The selected part goes to a track of its own, and stays at the same time.</summary>
    void SelectionToTrack()
    {
        if (_doc is not { } d || !_view.HasSelection || _busy || _recording) return;
        if (d.Others.Count + 1 >= MostTracks)
        {
            Tell($"There can be {MostTracks} tracks.", true);
            return;
        }
        var (from, to) = (_view.From, _view.To);
        _ = Work("Working", async () =>
        {
            var (left, moved) = await Task.Run(() =>
            {
                SoundData rest = SoundEdit.Silence(d.Sound, from, to), part = SoundEdit.Silence(SoundEdit.Keep(d.Sound, 0, to), 0, from);
                return ((rest, new SoundPeaks(rest)), (part, new SoundPeaks(part)));
            });
            var all = LanesOf(d).ToList();
            bool Inside(SoundLabel l) => l.From >= from && l.To <= to;
            all[d.Place] = new(all.Count == 1 ? d.Mix with { Name = d.Name } : d.Mix, left.Item1, left.Item2, [.. d.Labels.Where(l => !Inside(l))]);
            all.Insert(d.Place + 1, new(new($"{all[d.Place].Mix.Name}, part"), moved.Item1, moved.Item2, [.. d.Labels.Where(Inside)]));
            Set(WithLanes(d, all, d.Place + 1) with { Saved = false });
            ShowDoc(false, from, to);
        });
    }

    internal void RemoveTrack(int place)
    {
        if (_doc is not { Others.Count: > 0 } d || _busy || _recording || place > d.Others.Count) return;
        _playing?.Cancel();
        var all = LanesOf(d).ToList();
        all.RemoveAt(place);
        int chosen = Math.Min(place < d.Place ? d.Place - 1 : d.Place, all.Count - 1);
        Set(WithLanes(d, all, chosen) with { Saved = false });
        ShowDoc(true);
    }

    /// <summary>A track starts later with silence before it, so that it can be moved without tools of its own.</summary>
    void AskStart()
    {
        if (_doc is not { } d) return;
        int silent = d.Sound.Channels.Min(x => Array.FindIndex(x, v => v != 0) is >= 0 and var i ? i : 0);
        var fly = new Avalonia.Controls.Flyout();
        var number = new NumericUpDown { Value = Math.Round((decimal)silent / d.Sound.Rate, 2), Minimum = 0, Maximum = 3600, Increment = 0.1m, FormatString = "0.##", Width = 130 };
        AutomationProperties.SetName(number, "Track starts at");
        var hint = Ui.Hint("The sound of this track starts here. The other tracks stay where they are.");
        hint.MaxWidth = 300;
        var go = Ui.Button("Move", () =>
        {
            int wanted = (int)Math.Round((double)(number.Value ?? 0) * d.Sound.Rate);
            fly.Hide();
            if (wanted != silent) MoveTrack(silent, wanted);
        });
        go.Classes.Add("accent");
        fly.Content = Ui.Column(hint, Ui.Row(number, Ui.Hint("s"), go));
        ShowInMiddle(fly);
    }

    void MoveTrack(int silent, int wanted)
    {
        if (_doc is not { } d) return;
        _ = Work("Working", async () =>
        {
            if (SoundData.TooLong((long)d.Sound.Length - silent + wanted, d.Sound.Channels.Length, d.Sound.Rate)) throw new InvalidOperationException($"A sound can be {SoundData.LongestMinutes(d.Sound.Channels.Length)} minutes long.");
            var sound = await Task.Run(() => SoundEdit.Replace(d.Sound, 0, silent, new([new float[wanted]], d.Sound.Rate)));
            await Change(d, sound, [wanted > silent ? new(0, 0, wanted - silent) : new(0, silent - wanted, 0)]);
            ShowDoc(false, wanted, wanted);
        });
    }

    void AskDuck()
    {
        if (_doc is not { } d) return;
        var fly = new Avalonia.Controls.Flyout();
        var number = new NumericUpDown { Value = (decimal)d.Duck, Minimum = 1, Maximum = (decimal)TrackMixer.MostDuck, Increment = 1, FormatString = "0", Width = 130 };
        AutomationProperties.SetName(number, "How much quieter");
        var hint = Ui.Hint("The tracks with \"Quieter under speech\" go down by this much while another track is heard. 12 dB is a quarter of the height of the curve.");
        hint.MaxWidth = 320;
        var go = Ui.Button("Change", () =>
        {
            fly.Hide();
            double db = (double)(number.Value ?? (decimal)TrackMixer.UsualDuck);
            if (_busy || _recording || _doc is not { } now || now.Duck == db) return;
            Set(now with { Duck = db, Saved = false });
            ShowDoc(false, _view.From, _view.To);
        });
        go.Classes.Add("accent");
        fly.Content = Ui.Column(hint, Ui.Row(number, Ui.Hint("dB"), go));
        ShowInMiddle(fly);
    }

    // --- files of their own ------------------------------------------------------------

    static ClipProject ProjectOf(Doc d) => new(TracksOf(d), d.Place, d.Duck, d.Tags);

    static Doc FromProject(ClipProject p, string name, string? file, bool saved)
    {
        var all = p.Tracks.Select(t => new Lane(t.Mix, t.Sound, new(t.Sound), t.Labels)).ToList();
        return WithLanes(new(all[0].Sound, all[0].Peaks, name, file, saved) { Tags = p.Tags, Duck = p.Duck }, all, p.Active);
    }

    // --- after a crash -----------------------------------------------------------------

    static readonly Rescue Copies = new("ClipMacro", ClipProject.Ending);
    readonly Border _left = Rescue.NewBar();
    readonly DispatcherTimer _keep = new() { Interval = TimeSpan.FromSeconds(3) };

    /// <summary>Keeps copies of the tabs that are not saved. One that has not changed since the last time is not written again.</summary>
    internal Task KeepCopies() => Task.WhenAll(_tabs.Select(KeepCopy));

    static Task<bool> KeepCopy(Tab t)
    {
        if (t.Doc is not { Saved: false, Sound.Length: > 0 } d)
        {
            DropCopy(t);
            return Task.FromResult(true);
        }
        if (t.Kept == d) return Task.FromResult(true);
        t.Kept = d;
        return Copies.Keep(t.Id, d.Name, d.File, file => ProjectOf(d).Save(file, false));
    }

    static void DropCopy(Tab t)
    {
        if (t.Kept == null) return;
        t.Kept = null;
        Copies.Drop(t.Id);
    }

    /// <summary>The person has answered what is done with them. If the program stays open after all, they are kept again.</summary>
    void DropCopies()
    {
        foreach (var t in _tabs) DropCopy(t);
        _keep.Stop();
        if (_leave.Count > 0) _keep.Start();
    }

    void ShowLeft() => Copies.Show(_left, "sound", async left =>
    {
        if (!Free) return false;
        if (!_tab.Empty) NewTab();
        bool done = await Work($"Opening {left.Title}", async () =>
        {
            Set(await Task.Run(() => FromProject(ClipProject.Load(left.Copy), left.Title, left.File, false)));
            ShowDoc(true);
        });
        // The old copy goes only when there is a new one.
        return done && await KeepCopy(_tab);
    });
}
