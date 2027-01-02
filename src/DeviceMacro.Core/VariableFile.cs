using System.Text.Json;

namespace DeviceMacro.Core;

/// <summary>Keeps the variables that a macro asked to keep in a file, from one start of the app to the next.</summary>
public sealed class VariableFile : IDisposable
{
    /// <summary>A macro can change a variable many times in a second. The file is written once for all of them.</summary>
    const int Delay = 1000;

    readonly MacroVariables _variables;
    readonly string _file;
    readonly Action<string>? _log;
    readonly Timer _timer;
    readonly Lock _lock = new();
    bool _changed;

    public VariableFile(MacroVariables variables, string file, Action<string>? log = null)
    {
        (_variables, _file, _log) = (variables, file, log);
        _timer = new(_ => Save());
        try
        {
            if (File.Exists(file) && JsonSerializer.Deserialize(File.ReadAllText(file), ConfigJson.Default.DictionaryStringString) is { } kept) variables.Recall(kept);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { log?.Invoke($"The kept variables could not be read: {e.Message}"); }
        variables.RememberedChanged += Changed;
    }

    void Changed()
    {
        lock (_lock)
        {
            if (_changed) return;
            _changed = true;
            _timer.Change(Delay, Timeout.Infinite);
        }
    }

    void Save()
    {
        lock (_lock)
        {
            if (!_changed) return;
            _changed = false;
            try { SafeFile.Write(_file, JsonSerializer.Serialize(_variables.Remembered(), ConfigJson.Default.DictionaryStringString)); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { _log?.Invoke($"The kept variables could not be written: {e.Message}"); }
        }
    }

    public void Dispose()
    {
        _variables.RememberedChanged -= Changed;
        _timer.Dispose();
        Save();
    }
}
