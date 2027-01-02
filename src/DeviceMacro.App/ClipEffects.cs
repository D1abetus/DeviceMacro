using System.Diagnostics;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Threading;
using DeviceMacro.Core;

namespace DeviceMacro.App;

/// <summary>Hearing an effect before it is used, and the voice changer.</summary>
public sealed partial class ClipPart
{
    /// <summary>How much of the sound is heard, in seconds.</summary>
    const double Heard5 = 5;

    /// <summary>A button that plays some seconds with the effect, again and again, until it is pressed again or the small window closes.</summary>
    /// <param name="effect">Takes the present choices and gives what does the effect. The places are in the sound that it gets, which is a part of the whole.</param>
    /// <param name="around">How many seconds around the part the effect needs.</param>
    /// <returns>The button, and what is called when a choice was changed. What plays then goes on from the same place with the new choice.</returns>
    (Button Button, Action Changed) Previewed(Flyout fly, Func<Func<SoundData, int, int, SoundData>> effect, double around = 1)
    {
        CancellationTokenSource? all = null, now = null;
        bool again = false;
        var wait = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(180) };
        var button = new Button { Content = "Preview" };
        ToolTip.SetTip(button, "Plays some seconds of it with the effect. The sound is not changed yet, and the choices can be moved meanwhile.");
        wait.Tick += (_, _) =>
        {
            wait.Stop();
            again = true;
            now?.Cancel();
        };
        void Changed()
        {
            if (all == null) return;
            wait.Stop();
            wait.Start();
        }
        void Stop()
        {
            wait.Stop();
            all?.Cancel();
            now?.Cancel();
        }
        button.Click += (_, _) => { if (all != null) Stop(); else _ = Run(); };
        fly.Closed += (_, _) => Stop();
        return (button, Changed);

        async Task Run()
        {
            if (_doc is not { Sound: { Length: > 0 } s } || _busy || _recording) return;
            _playing?.Cancel();
            EndPause();
            using var stop = all = new();
            button.Content = "Stop";
            int first = _view.HasSelection || _view.From < s.Length - s.Rate / 2 ? _view.From : 0, last = Math.Min(_view.HasSelection ? _view.To : s.Length, first + (int)(Heard5 * s.Rate));
            int start = Math.Max(0, first - (int)(around * s.Rate)), end = (int)Math.Min(s.Length, last + (long)(around * s.Rate));
            string file = Path.Combine(Path.GetTempPath(), $"devicemacro-{Guid.NewGuid():N}.wav");
            DispatcherTimer? line = null;
            double at = 0;
            try
            {
                var near = await Task.Run(() => SoundEdit.Keep(s, start, end));
                SoundData? made = null;
                HeardFrom(first);
                while (!stop.IsCancellationRequested)
                {
                    if (made == null || again)
                    {
                        again = false;
                        var act = effect();
                        made = await Task.Run(() => act(near, first - start, last - start) is var m ? SoundEdit.Keep(m, first - start, Math.Max(first - start + 1, last - start + m.Length - near.Length)) : null);
                    }
                    using var turn = now = CancellationTokenSource.CreateLinkedTokenSource(stop.Token);
                    int from = (int)(at * made!.Length);
                    await Task.Run(() => Wav.Write(file, SoundEdit.Keep(made, from, made.Length)));
                    if (again || stop.IsCancellationRequested) continue;
                    var over = await Task.Factory.StartNew(() => _model.Preview(file, turn.Token), CancellationToken.None, TaskCreationOptions.DenyChildAttach, TaskScheduler.Default);
                    var clock = Stopwatch.StartNew();
                    double Place() => Math.Min(1, (from + clock.Elapsed.TotalSeconds * made.Rate) / made.Length);
                    line = new(TimeSpan.FromMilliseconds(33), DispatcherPriority.Render, (_, _) => Heard(first + Place() * (last - first)));
                    line.Start();
                    try { await over; }
                    catch (OperationCanceledException) { }
                    line.Stop();
                    now = null;
                    if (again) at = Place() is var p && p < 0.95 ? p : 0;
                    // A sound that can't be played ends at once, and must not be tried for ever.
                    else if (clock.Elapsed.TotalSeconds < (made.Length - from) / (double)made.Rate * 0.5) break;
                    else at = 0;
                }
            }
            catch (Exception e)
            {
                Log.Write($"The preview was not played: {e}");
                Tell(e.Message, true);
            }
            finally
            {
                line?.Stop();
                wait.Stop();
                (all, now, again) = (null, null, false);
                Heard(null);
                button.Content = "Preview";
                _ = Task.Run(() =>
                {
                    try { File.Delete(file); }
                    catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Write($"A temporary sound was left: {e.Message}"); }
                });
            }
        }
    }

    /// <summary>A slider for the same number, which is easier to move while the sound is heard.</summary>
    static Slider SliderOf(NumericUpDown box, double least, double most, double step, Action? changed = null)
    {
        var slider = new Slider { Minimum = least, Maximum = most, Value = (double)(box.Value ?? 0), TickFrequency = step, IsSnapToTickEnabled = true, MinWidth = 210 };
        AutomationProperties.SetName(slider, $"{AutomationProperties.GetName(box)} slider");
        bool same = false;
        slider.ValueChanged += (_, e) =>
        {
            if (same) return;
            same = true;
            box.Value = Math.Round((decimal)e.NewValue, 2);
            same = false;
        };
        box.ValueChanged += (_, e) =>
        {
            if (!same)
            {
                same = true;
                slider.Value = Math.Clamp((double)(e.NewValue ?? 0), least, most);
                same = false;
            }
            changed?.Invoke();
        };
        return slider;
    }

    enum Voice { Pitch, Robot, Echo, Radio, Backwards }
    Voice _voice = Voice.Pitch;
    double _semitones = 4, _robot = 110, _echoGap = 0.3, _echoLoud = 50, _radio = 60;

    Func<SoundData, int, int, SoundData> VoiceNow()
    {
        var (voice, semitones, robot, gap, loud, radio) = (_voice, _semitones, _robot, _echoGap, _echoLoud, _radio);
        return (s, from, to) => voice switch
        {
            Voice.Robot => VoiceEffects.Robot(s, from, to, robot),
            Voice.Echo => VoiceEffects.Echo(s, from, to, gap, loud / 100),
            Voice.Radio => VoiceEffects.Radio(s, from, to, radio / 100),
            Voice.Backwards => VoiceEffects.Backwards(s, from, to),
            _ => Higher(s, from, to, semitones)
        };
    }

    /// <summary>Changes how high the part is, and its length stays.</summary>
    internal static SoundData Higher(SoundData s, int from, int to, double semitones)
    {
        if (semitones == 0) return s;
        double times = Math.Pow(2, semitones / 12);
        var part = SoundFiles.Slower(SoundStretch.Stretch(SoundEdit.Keep(s, from, to), times), 1 / times);
        return SoundEdit.Replace(s, from, to, SoundEdit.WithLength(part, to - from));
    }

    void AskVoice()
    {
        var fly = new Flyout();
        var (preview, changed) = Previewed(fly, VoiceNow);
        var body = new ContentControl();
        Control Number(string name, string unit, double now, double least, double most, double step, Action<double> set, string? tip = null)
        {
            var box = new NumericUpDown { Value = (decimal)now, Minimum = (decimal)least, Maximum = (decimal)most, Increment = (decimal)step, FormatString = "0.##", Width = 120 };
            AutomationProperties.SetName(box, name);
            if (tip != null) ToolTip.SetTip(box, tip);
            var slider = SliderOf(box, least, most, step, () => { set((double)(box.Value ?? (decimal)now)); changed(); });
            return Ui.Column(Ui.Hint(name), Ui.Row(slider, box, Ui.Hint(unit)));
        }
        void Show() => body.Content = _voice switch
        {
            Voice.Robot => Number("Tone", "Hz", _robot, 50, 300, 5, v => _robot = v, "How high the robot speaks"),
            Voice.Echo => Ui.Column(Number("Time between the echoes", "s", _echoGap, 0.05, 1.5, 0.05, v => _echoGap = v), Number("How loud they are", "%", _echoLoud, 5, 85, 5, v => _echoLoud = v)),
            Voice.Radio => Number("Strength", "%", _radio, 0, 100, 5, v => _radio = v),
            Voice.Backwards => Ui.Hint("The end is heard first."),
            _ => Number("Higher or lower", "semitones", _semitones, -12, 12, 1, v => _semitones = v, "12 is one octave. Below zero is lower.")
        };
        var kinds = Ui.Choice<Voice>([("Higher or lower", Voice.Pitch), ("Robot", Voice.Robot), ("Echo", Voice.Echo), ("Radio", Voice.Radio), ("Backwards", Voice.Backwards)], _voice, v =>
        {
            _voice = v;
            Show();
            changed();
        });
        AutomationProperties.SetName(kinds, "Voice");
        kinds.Width = 200;
        Show();
        var go = Ui.Button("Apply", () =>
        {
            fly.Hide();
            var act = VoiceNow();
            // The last echoes make the sound longer.
            Edit((s, from, to) => act(s, from, to) is var made ? (made, from, to + made.Length - s.Length) : default);
        });
        go.Classes.Add("accent");
        var hint = Ui.Hint("Changes the selection, or everything when nothing is selected. The length stays the same.");
        hint.MaxWidth = 440;
        fly.Content = Ui.Column(Ui.Heading("Voice changer"), hint, kinds, body, Ui.Row(go, preview));
        ShowInMiddle(fly);
    }
}
