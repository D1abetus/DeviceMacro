namespace DeviceMacro.Core;

/// <summary>What can be cleaned from a recording by itself, without listening to it in ClipMacro.</summary>
public enum SoundFix { Normalize, Hum, Breaths, Silence, Clicks }

public static class SoundFixes
{
    /// <summary>What counts as silence in decibels, the longest pause that stays and what is left of a longer one, in seconds.</summary>
    public const double Silent = -40, LongestPause = 0.5, Left = 0.2;

    /// <summary>A recording that has nothing to clean stays as it is, and that is not an error.
    /// Does them in the order that works best, whatever order they are in: the faults first, and the volume when nothing changes it any more.</summary>
    public static SoundData Apply(SoundData s, IReadOnlyCollection<SoundFix> fixes)
    {
        // Something this short would be taken as a click itself.
        if (fixes.Contains(SoundFix.Clicks) && s.Length > 2 * SoundRepair.ShortestSearch * s.Rate) s = SoundRepair.Repair(s, 0, s.Length).Sound;
        if (fixes.Contains(SoundFix.Hum)) s = Dehum.Find(s, 0, s.Length) ?? s;
        if (fixes.Contains(SoundFix.Breaths)) s = Pauses.QuietBreaths(s, 0, s.Length).Sound;
        // When all of it is that quiet, nothing would be left.
        if (fixes.Contains(SoundFix.Silence) && SoundEdit.Peak(s, 0, s.Length) >= Math.Pow(10, Silent / 20)) s = Pauses.Shorten(s, 0, s.Length, Silent, LongestPause, Left).Sound;
        // One with only silence in it can't be made louder, and is saved as it is.
        if (fixes.Contains(SoundFix.Normalize) && SoundEdit.Peak(s, 0, s.Length) >= 1e-5) s = SoundEdit.Normalize(s, 0, s.Length);
        return s;
    }
}
