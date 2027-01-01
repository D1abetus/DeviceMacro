using System.Text.Json;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DeviceMacro.App;
using DeviceMacro.Core;

namespace DeviceMacro.Tests;

/// <summary>The steps about clock times, days, durations and the time zone.</summary>
public partial class UiTests
{
    // 2027-01-01 is a Friday.
    static DateTime At(string time) => DateTime.Parse(time, System.Globalization.CultureInfo.InvariantCulture);
    static MacroStep Between(string? from, string? to, DaysOf? on = null, string? day = null, params DayOfWeek[] weekdays) =>
        new() { Kind = StepKind.IfTime, Text = from, To = to, On = on, Title = day, Weekdays = weekdays.Length > 0 ? [.. weekdays] : null };

    [Theory]
    [InlineData("08:00", "16:00", "08:00", true)]
    [InlineData("08:00", "16:00", "15:59:59", true)]
    [InlineData("08:00", "16:00", "16:00", false)]
    [InlineData("08:00", "16:00", "07:59", false)]
    [InlineData("22:00", "06:00", "23:00", true)]
    [InlineData("22:00", "06:00", "05:59", true)]
    [InlineData("22:00", "06:00", "06:00", false)]
    [InlineData("20:00", "", "23:59:59", true)]
    [InlineData("20:00", "00:00", "00:00", false)]
    [InlineData("", "06:00", "00:00", true)]
    [InlineData("", "", "12:00", true)]
    public void The_time_is_between(string from, string to, string now, bool so) => Assert.Equal(so, ClockTime.IsNow(Between(from, to), At("2027-01-01 " + now)));

    [Fact]
    public void The_days_of_a_time()
    {
        bool So(MacroStep s, string now) => ClockTime.IsNow(s, At(now));
        var friday = Between("22:00", "06:00", DaysOf.Weekdays, null, DayOfWeek.Friday);
        Assert.True(So(friday, "2027-01-01 23:00"));
        // The night of Friday goes on to Saturday morning, and the one of Thursday does not count.
        Assert.True(So(friday, "2027-01-02 05:00"));
        Assert.False(So(friday, "2027-01-01 05:00"));
        Assert.False(So(friday, "2027-01-02 23:00"));
        var last = Between("", "", DaysOf.MonthDay, "31");
        Assert.True(So(last, "2027-02-28 12:00"));
        Assert.False(So(last, "2027-03-30 12:00"));
        foreach (string date in new[] { "2027-12-24", "24.12.2027", "24 December 2027", "December 24, 2027", "24.12.", "24.12" }) Assert.True(So(Between("", "", DaysOf.Date, date), "2027-12-24 01:00"));
        Assert.True(So(Between("", "", DaysOf.Date, "24.12."), "2030-12-24 01:00"));
        Assert.False(So(Between("", "", DaysOf.Date, "2027-12-24"), "2030-12-24 01:00"));
        foreach (var bad in new[] { Between("8", ""), Between("", "", DaysOf.Date, "12/24/2027"), Between("", "", DaysOf.Date), Between("", "", DaysOf.MonthDay, "32"), Between("", "", DaysOf.Weekdays), new() { Kind = StepKind.IfTime, Target = "Nowhere" } })
            Assert.Throws<InvalidOperationException>(() => So(bad, "2027-01-01 12:00"));
    }

    [Fact]
    public void Waiting_goes_to_the_next_day_that_suits()
    {
        DateTime Next(DaysOf on, string? day, string now, bool? goOn = null, params DayOfWeek[] weekdays) =>
            ClockTime.Next(new() { Kind = StepKind.WaitTime, Text = "08:00", On = on, Title = day, GoOn = goOn, Weekdays = [.. weekdays] }, At(now));
        Assert.Equal(At("2027-01-04 08:00"), Next(DaysOf.Weekdays, null, "2027-01-01 09:00", null, DayOfWeek.Monday, DayOfWeek.Friday));
        Assert.Equal(At("2027-01-08 08:00"), Next(DaysOf.Weekdays, null, "2027-01-01 08:00", null, DayOfWeek.Friday));
        Assert.Equal(At("2027-01-01 09:00"), Next(DaysOf.Weekdays, null, "2027-01-01 09:00", true, DayOfWeek.Friday));
        // On a day that does not suit, nothing has passed.
        Assert.Equal(At("2027-01-04 08:00"), Next(DaysOf.Weekdays, null, "2027-01-01 09:00", true, DayOfWeek.Monday));
        Assert.Equal(At("2027-02-28 08:00"), Next(DaysOf.MonthDay, "31", "2027-01-31 09:00"));
        Assert.Equal(At("2104-02-29 08:00"), Next(DaysOf.Date, "29.2.", "2096-02-29 09:00"));
        Assert.Equal(At("2040-05-06 08:00"), Next(DaysOf.Date, "2040-05-06", "2027-01-31 09:00"));
        Assert.Equal(At("2027-01-31 09:00"), Next(DaysOf.Date, "2027-01-30", "2027-01-31 09:00", true));
        Assert.Equal("The time 08:00 on 2027-01-30 has passed.", Assert.Throws<InvalidOperationException>(() => Next(DaysOf.Date, "2027-01-30", "2027-01-31 09:00")).Message);
    }

    [Fact]
    public void Another_time_zone_has_its_own_clock()
    {
        // These names are the ones that Windows has. The computer that tests can be anywhere, so the moments are compared as UTC.
        var utc = new DateTime(2027, 1, 1, 20, 0, 0, DateTimeKind.Utc);
        const string tokyo = "Tokyo Standard Time", york = "Eastern Standard Time";
        var s = Between("05:00", "05:01", DaysOf.Weekdays, null, DayOfWeek.Saturday);
        s.Target = tokyo;
        Assert.True(ClockTime.IsNow(s, utc.ToLocalTime()));
        DateTime Next(string zone, string time, DateTime from) => ClockTime.Next(new() { Kind = StepKind.WaitTime, Text = time, Target = zone }, from.ToLocalTime()).ToUniversalTime();
        Assert.Equal(new DateTime(2027, 1, 1, 23, 0, 0), Next(tokyo, "08:00", utc));
        // In New York the clock jumps from 02:00 to 03:00 on this night.
        Assert.Equal(new DateTime(2027, 3, 14, 7, 30, 0), Next(york, "02:30", new(2027, 3, 14, 6, 0, 0, DateTimeKind.Utc)));
        var at = new DateTimeOffset(utc);
        Assert.Equal(["Eastern Standard Time", "-05:00", "-300"], ClockTime.ZoneValues.Select(z => ClockTime.Zone(z.Value, TimeZoneInfo.FindSystemTimeZoneById(york), at)));
        Assert.Equal("+05:30", ClockTime.Zone("offset", TimeZoneInfo.FindSystemTimeZoneById("India Standard Time"), at));
    }

    [Fact]
    public void A_duration_is_saved_in_the_way_that_was_chosen()
    {
        Assert.Equal(["5400500", "5400.5", "90.008", "1:30:00"], Choices.Durations.Select(d => Choices.Duration(TimeSpan.FromMilliseconds(5_400_500), d.Format)));
        Assert.Equal("24:00:00", Choices.Duration(TimeSpan.FromDays(1), "h:mm:ss"));
    }

    [Fact]
    public async Task The_time_steps_play()
    {
        var desk = new FakeDesktop();
        MacroStep end = new() { Kind = StepKind.EndIf };
        var got = await PlayCommand(desk, new() { Kind = StepKind.CreateVariable, Variable = "day", Text = DateTime.Now.AddDays(-3).ToString("yyyy-MM-dd") },
            Between("", "", DaysOf.Date, "{day}"), Typed("no"), end, new() { Kind = StepKind.ReadZone, Variable = "zone" }, Between("", ""), Typed("{zone}"), end);
        Assert.Empty(got.Problems);
        Assert.Equal("text:" + TimeZoneInfo.Local.Id, got.Typed);
        Assert.Equal("No variable is chosen on line 1.", MacroBlocks.Problem([new() { Kind = StepKind.ReadZone }]));
    }

    [AvaloniaFact]
    public void The_time_steps_have_words_and_are_saved()
    {
        var s = Between("08:00", "16:00", DaysOf.Weekdays, null, DayOfWeek.Sunday, DayOfWeek.Monday);
        Assert.Equal("IF the time is 08:00 to 16:00 on Mon, Sun", MacroText.Describe(s));
        var back = JsonSerializer.Deserialize(JsonSerializer.Serialize(new Macro { Steps = [s] }, ConfigJson.Default.Macro), ConfigJson.Default.Macro)!.Steps[0];
        Assert.Equal(MacroText.Describe(s), MacroText.Describe(back));
        var copy = s.Copy();
        copy.Weekdays!.Clear();
        Assert.Equal(2, s.Weekdays!.Count);
        var date = Between("", "", DaysOf.Date, "24.12.");
        date.Not = true;
        Assert.Equal("IF the day is not 24.12.", MacroText.Describe(date));
        Assert.Equal("IF the time is 20:00 to 24:00", MacroText.Describe(Between("20:00", "")));
        MacroStep wait = new() { Kind = StepKind.WaitTime, Text = "08:30", On = DaysOf.MonthDay, Title = "15", Target = "UTC" };
        Assert.Equal(("Wait until the time is 08:30 on day 15 of the month", "in the time zone UTC"), (MacroText.Describe(wait), MacroText.Details(wait)));
        var zone = Choice("Save the time zone").Make();
        MacroVariables.GiveNames(zone, []);
        Assert.Equal("Save the time zone → time_zone", MacroText.Describe(zone));
        var duration = Choice("Choose a duration").Make();
        MacroVariables.GiveNames(duration, []);
        duration.Text = "How long?";
        Assert.Equal(("Choose a duration: \"How long?\" → duration", "5 min at first, in milliseconds, without a time limit"), (MacroText.Describe(duration), MacroText.Details(duration)));
    }

    [AvaloniaFact]
    public void The_time_steps_have_their_settings()
    {
        using var model = Model(new FakeInput(), new FakeDesktop(), new FakeWatcher());
        static bool Says(Window d, string text)
        {
            Dispatcher.UIThread.RunJobs();
            return d.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text?.Contains(text) == true);
        }
        static void Days(Window d, int index)
        {
            d.GetVisualDescendants().OfType<ComboBox>().First(c => c.ItemsSource is string[] { Length: 4 } all && all[0] == "Every day").SelectedIndex = index;
            Dispatcher.UIThread.RunJobs();
        }
        static void Write(Window d, string now, string text)
        {
            d.GetVisualDescendants().OfType<TextBox>().First(t => t.Text == now).Text = text;
            Dispatcher.UIThread.RunJobs();
        }
        var d = Settings(model, Choice("IF time or day").Make(), true);
        Days(d, 1);
        Assert.Equal(5, d.Step.Weekdays!.Count);
        d.GetVisualDescendants().OfType<CheckBox>().Single(c => c.Content as string == "Sat").IsChecked = true;
        Assert.Equal(DayOfWeek.Saturday, d.Step.Weekdays[^1]);
        Shot(d, "311-if-time-settings");
        Days(d, 0);
        Write(d, "08:00", "");
        Write(d, "16:00", "");
        Click(d, "Test");
        Assert.True(Says(d, "Yes, that is so now."));
        Days(d, 3);
        Write(d, DateTime.Now.ToString("yyyy-MM-dd"), "soon");
        Click(d, "Test");
        Assert.True(Says(d, "\"soon\" is not a date."));
        d.Close();

        d = Settings(model, Choice("Wait for a clock time").Make(), true);
        Days(d, 3);
        Write(d, DateTime.Now.ToString("yyyy-MM-dd"), "2000-01-01");
        Assert.True(Says(d, "The time 12:00 on 2000-01-01 has passed."));
        Days(d, 2);
        Assert.Equal("1", d.Step.Title);
        Assert.True(Says(d, "Now it would wait until"));
        Shot(d, "312-wait-clock-settings");
        d.Close();

        d = Settings(model, Choice("Save the time zone").Make(), true);
        Shot(d, "313-time-zone-settings");
        d.Close();
    }

    [AvaloniaFact]
    public void The_window_for_a_duration_gives_it()
    {
        List<Window> seen = [];
        using var _ = Window.WindowOpenedEvent.AddClassHandler<ChooseWindow>((w, _) => seen.Add(w));
        var answer = ChooseWindow.Ask(ChooseStep(ChoiceOf.Duration, s => (s.Text, s.Ms) = ("How long is the break?", 900_000)), default);
        Dispatcher.UIThread.RunJobs();
        var w = seen[^1];
        Shot(w, "314-choose-duration");
        var parts = w.GetVisualDescendants().OfType<NumericUpDown>().ToList();
        Assert.Equal([0, 15, 0], parts.Select(p => (int)p.Value!));
        parts[0].Value = 24;
        Click(w, "OK");
        Dispatcher.UIThread.RunJobs();
        // More than a day is not taken.
        Assert.False(answer.IsCompleted);
        (parts[0].Value, parts[2].Value) = (1, 5);
        Click(w, "OK");
        Dispatcher.UIThread.RunJobs();
        Assert.Equal("4505000", answer.GetAwaiter().GetResult());
    }
}
