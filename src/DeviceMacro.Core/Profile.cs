using System.Text.Json;
using System.Text.Json.Serialization;

namespace DeviceMacro.Core;

/// <summary>Hold plays the steps once and keeps their keys and mouse buttons down until the button is let go.</summary>
public enum RepeatMode { Once, WhileHeld, Toggle, Hold }
public enum StepKind { KeyDown, KeyUp, KeyPress, Shortcut, Text, Wait, Click, MouseDown, MouseUp, MouseMove, Launch, Focus, Media, Url, Scroll, Sound, StopSounds, PadColor, PadPage, PadStealth, DeckPage, DeckStealth,
    MousePath, MouseDpi, WaitWindow, WaitInput, WaitProcess, CopyFile, MoveFile, DeleteFile, CloseWindow, ClearClipboard, SetClipboard, PasteClipboard, TypeDate,
    FindPixel, FindImage, IfWindow, IfWindowActive, IfFile, IfClipboard, IfPixel, IfImage, Else, EndIf, Repeat, EndRepeat, LeaveRepeat, StopMacro, RunMacro, Message, Power, Comment, Headset, Obs, Discord, PlaceWindow, Record, PlayClip, GamepadPress, GamepadDown, GamepadUp, GamepadStick, SteamMouse, FindText, IfText, Label, GoToLabel, AppVolume, Screenshot, WaitPixel, PowerShell,
    CreateVariable, SetVariable, Calculate, SaveVariable, DataList, ScanCode, Print, VirtualDesktop, Office, IfPing, PrintWindow, IfVariable, IfDns, ReadText, ReadCode, FindObject, ScanObjects, WaitImage, ChangeWindow,
    WaitScreen, WaitClipboard, WaitFile, WaitTime, Ask, IfAsk, IfCode, IfObject, WaitObject,
    WaitVoice, IfVoice, Speak, WaitSound, Dictate,
    Wifi, IfWifi, ConnectWifi, Bluetooth, IfBluetooth, ConnectBluetooth, WakeComputer,
    Choose, Notify,
    ChangeProfile, IfProfile, IfDevice,
    IfProgram, IfBattery, IfCharging, IfNetwork, IfIdle,
    Wallpaper, ScreenKeyboard,
    ReadSignal, WaitSignal, IfSignal,
    IfTime, ReadZone,
    SaveLoad, IfLoad,
    ScanWifi, IfNearWifi, ScanBluetooth, IfNearBluetooth,
    Fork, WaitBranch, StopBranch, CatchFailure, StartMacro, StopOtherMacro, WriteLog,
    StickMouse, KeyLight, PadShow,
    RecordScreen, SaveLast,
    Group, EndGroup,
    WheelMenu,
    ChangeText, ReadFile, ListFolder, MakeFolder, Zip, Unzip, ReadExcel, WriteExcel, MouseDrag, TypeSecret,
    SystemVolume, MuteMicrophone, SoundDevice, Brightness, ScreenOff, DarkMode, KeepAwake, DiscordMessage, Email, MakeCode, CameraPicture }
public static class StepKinds
{
    /// <summary>The step starts another macro, which must be at hand.</summary>
    public static bool PlaysMacro(this StepKind k) => k is StepKind.RunMacro or StepKind.StartMacro;
    /// <summary>These steps, all from after version 0.49, can save something to <see cref="MacroStep.Variable"/>.</summary>
    public static bool SavesMore(this StepKind k) => k is StepKind.ChangeText or StepKind.ReadFile or StepKind.ListFolder or StepKind.ReadExcel or StepKind.SystemVolume or StepKind.MakeCode or StepKind.CameraPicture;
}
/// <summary>What the person chooses while a macro plays.</summary>
public enum ChoiceOf { List, File, Folder, Date, Color, Duration }
/// <summary>The days that a clock time is for. Without this, every day.</summary>
public enum DaysOf { Weekdays, MonthDay, Date }
/// <summary>Where a color or an image is looked for. Place is the spot it was captured from, and Drawn is what the person draws while the macro plays.</summary>
public enum SearchArea { Screen, Window, Region, Place, Drawn }
/// <summary>The last four compare numbers and are only for variables.</summary>
public enum TextTest { Equals, Contains, Empty, More, Less, AtLeast, AtMost }
public enum PowerAction { ShutDown, Restart, Sleep, Lock, LogOut }
/// <summary>What happens with the virtual desktops of Windows. For GoTo, Count is the number of the desktop, from 1.</summary>
public enum DesktopAction { Next, Previous, GoTo, New, Close, TaskView }
/// <summary>How the background picture of the desktop is placed, with the numbers that Windows has for them.</summary>
public enum WallpaperFit { Center, Tile, Stretch, Fit, Fill, Span }
/// <summary>What happens to a window. OnTop keeps it over the other windows.</summary>
public enum WindowChange { Minimize, Maximize, Restore, OnTop, SeeThrough }
public enum MouseButton { Left, Right, Middle, Forward, Back }
/// <summary>What is printed on the keys of the keyboard.</summary>
public enum Keyboards { Nordic, UnitedStates, UnitedKingdom, German, French, Spanish }
public enum MediaAction { PlayPause, Next, Previous, Stop, Mute, VolumeUp, VolumeDown }
public enum LightEffect { Static, Breathing, Wave, Cycle, Off, Ripple, Rain, Fire, Stars, PressWave, Gradient, Music }

/// <summary>One line of a macro. Each kind uses only the fields it needs; the rest stay out of the file.</summary>
public sealed class MacroStep
{
    public StepKind Kind { get; set; }
    /// <summary>Key id, for key steps.</summary>
    public string? Key { get; set; }
    /// <summary>Key ids pressed together, modifiers first.</summary>
    public List<string>? Shortcut { get; set; }
    public string? Text { get; set; }
    /// <summary>How long to wait, or how long to hold a key or button. A hold without a time lasts until it is let go.
    /// For text, the pause after each letter.</summary>
    public int? Ms { get; set; }
    /// <summary>For waiting: up to this many milliseconds more, by chance.</summary>
    public int? RandomMs { get; set; }
    /// <summary>Screen position in pixels, for moving the mouse. For a wheel step without a Count, Y is the number of notches.</summary>
    public int? X { get; set; }
    public int? Y { get; set; }
    public MouseButton? Button { get; set; }
    /// <summary>What to open or print, the sound file to play, or the program whose window to bring to the front or whose volume to change, the server to ping, the name to ask from DNS, the Wi-Fi network or Bluetooth device, or the MAC address of the computer to wake.</summary>
    public string? Target { get; set; }
    /// <summary>What a program is opened with. For a question, the answer that is in the field at first.</summary>
    public string? Arguments { get; set; }
    /// <summary>Part of the window title. Empty matches any window of the program.</summary>
    public string? Title { get; set; }
    public MediaAction? Media { get; set; }
    /// <summary>0 to 100, for sounds and for the volume of a program. Null when a program is muted or unmuted instead.</summary>
    public int? Volume { get; set; }
    /// <summary>A sound starts again without a pause until it is stopped. The same button stops it.</summary>
    public bool? Loops { get; set; }
    /// <summary>For a sound: how long it takes to come to its volume, and to go quiet when it is stopped.</summary>
    public int? FadeInMs { get; set; }
    public int? FadeOutMs { get; set; }
    /// <summary>A sound that starts stops the others of the same group.</summary>
    public string? Group { get; set; }
    /// <summary>What happens to the lights of a keyboard. Texts are the keys, or null for all, Color the color, Ms how long it stays and Count how many times it flashes.</summary>
    public LightStep? Light { get; set; }
    /// <summary>For a pad's look. No color means the pad's own look.</summary>
    public string? Color { get; set; }
    public PadEffect? Effect { get; set; }
    /// <summary>Id of the Launchpad or Stream Deck page to open, or of the light show to play.</summary>
    public string? Page { get; set; }

    // From version 0.12 on, with the Macro Recorder.
    /// <summary>Key ids held down around the key: Ctrl, Shift, Alt or Win.</summary>
    public List<string>? Modifiers { get; set; }
    /// <summary>For waiting: at least this many milliseconds more.</summary>
    public int? RandomMinMs { get; set; }
    /// <summary>Moves the spot by up to this many pixels, by chance.</summary>
    public int? RandomPixels { get; set; }
    /// <summary>X and Y count from the corner of the window in front instead of the screen.</summary>
    public bool? InWindow { get; set; }
    /// <summary>How much the way of the mouse wanders, 0 to 100. Null jumps straight to the spot.</summary>
    public int? Wander { get; set; }
    /// <summary>A recorded mouse movement, see <see cref="MouseTrail"/>.</summary>
    public string? Trail { get; set; }
    /// <summary>The wheel turns to the side: right is positive.</summary>
    public bool? Sideways { get; set; }
    /// <summary>Turns a condition around, or waits for something to go away.</summary>
    public bool? Not { get; set; }
    /// <summary>How long to wait or look. 0 is without an end.</summary>
    public int? TimeoutMs { get; set; }
    /// <summary>The macro goes on when the time runs out, nothing is found, the app is not open or the command failed. Otherwise it stops. For a clock time that has passed today: it is not waited for until tomorrow.
    /// For a question with Yes and No, null is that no answer in time is a No, and false is that the macro stops.</summary>
    public bool? GoOn { get; set; }
    /// <summary>The name of a <see cref="StepKind.Label"/> step, or the label to go to. For steps with a time limit, where the macro goes on when the time runs out, for the volume of an app that is not open and for a command that failed, and null when it does not go to a label.</summary>
    public string? Label { get; set; }
    public bool? AsAdmin { get; set; }
    /// <summary>What is waited for of a file or folder. Null is any change.</summary>
    public FileEvent? Event { get; set; }
    /// <summary>Waits until the program is open, the file is copied, the text is typed, the command has ended or no program writes to the file that is waited for.</summary>
    public bool? Finish { get; set; }
    /// <summary>Where a file is copied or moved to.</summary>
    public string? To { get; set; }
    /// <summary>For a barcode or QR code, null is any code.</summary>
    public TextTest? Test { get; set; }
    /// <summary>How far each of red, green and blue may be from the wanted one. 0 is identical.</summary>
    public int? Tolerance { get; set; }
    /// <summary>The image to look for, see <see cref="Picture"/>.</summary>
    public string? Image { get; set; }
    /// <summary>Left, top, width and height of the part of <see cref="Image"/> to look for. All of it without this.</summary>
    public List<int>? Frame { get; set; }
    /// <summary>The image is found also when it is smaller or bigger on the screen, see <see cref="SizeSearch"/>. Not for <see cref="SearchArea.Place"/>.</summary>
    public bool? AnySize { get; set; }
    /// <summary>How much, in percent, an image of another size must look like the wanted one. Null is <see cref="SizeSearch.UsualAlike"/>.</summary>
    public int? Alike { get; set; }
    /// <summary>For a click with an <see cref="Image"/>: where in the image the click goes, from its left and top. The image is looked for first, and X and Y are where it was when it was recorded.</summary>
    public List<int>? Aim { get; set; }
    /// <summary>For a "Create variable" step: the value is kept also after the app closes, and then the value at the start is only for the first time.</summary>
    public bool? Remember { get; set; }
    /// <summary>How exactly a spoken word must match, 0 to 1. Null is <see cref="VoiceCommands.UsualThreshold"/>.</summary>
    public double? Threshold { get; set; }
    /// <summary>False when a spoken word counts only on its own. Otherwise it can be a part of a longer sentence, as in VoiceMacro.</summary>
    public bool? Sentences { get; set; }
    /// <summary>A place is for an image of one size only, because everything moves when the sizes change.</summary>
    [JsonIgnore] public bool FindsSizes => AnySize == true && Area != SearchArea.Place;
    public SearchArea? Area { get; set; }
    /// <summary>Left, top, width and height in pixels, for <see cref="SearchArea.Region"/>.</summary>
    public List<int>? Region { get; set; }
    /// <summary>The new size of a window. Null leaves it as it is, like X and Y do with its place.</summary>
    public int? Width { get; set; }
    public int? Height { get; set; }
    public bool? MoveThere { get; set; }
    /// <summary>The texts to look for on the screen, the most important first.</summary>
    public List<string>? Texts { get; set; }
    /// <summary>A text that is only a part of a longer word does not count.</summary>
    public bool? WholeWords { get; set; }
    /// <summary>Where the mouse goes when the text is in many places, or which one of many codes is read. Null is the topmost.</summary>
    public WhichPlace? Which { get; set; }
    /// <summary>Goes to any spot of the image or text instead of its middle.</summary>
    public bool? AnySpot { get; set; }
    /// <summary>The spot of it that the mouse goes to, when that is not any spot. Null is the middle.</summary>
    public SpotOn? MouseSpot { get; set; }
    /// <summary>How many rounds, and 0 is without an end. For a mouse click, 2 is a double click. For a change on the screen, how many percent of the area must change, or null for any change.</summary>
    public int? Count { get; set; }
    /// <summary>How many notches a wheel step turns: up and right are positive. Up to version 0.36 they were in Y, also when that was the place where the mouse goes first.</summary>
    [JsonIgnore] public int Notches => Count ?? Y ?? 1;
    /// <summary>For REPEAT: the condition that is checked before every round. The rounds end when it is not so. Null repeats without a condition.</summary>
    public MacroStep? If { get; set; }
    /// <summary>The condition of a REPEAT is checked only before the first round.</summary>
    public bool? IfOnce { get; set; }
    /// <summary>The condition of a REPEAT is checked after every round instead, and the rounds end when it is so. The first round is always played.</summary>
    public bool? Until { get; set; }
    /// <summary>A REPEAT with one round for each line of a list or a text file, see <see cref="MacroVariables.Lines"/>. The line goes to the <see cref="Variable"/>.</summary>
    public bool? Each { get; set; }
    public string? MacroId { get; set; }
    /// <summary>A date format of .NET. Null or empty is the usual one of the step. For a duration one of <see cref="Choices.Durations"/>, and for the time zone one of <see cref="ClockTime.ZoneValues"/>.</summary>
    public string? Format { get; set; }
    public PowerAction? Power { get; set; }
    public DesktopAction? Desktop { get; set; }
    /// <summary>For SeeThrough, Count is how see-through the window is made, in percent. OnTop and SeeThrough use Turn too.</summary>
    public WindowChange? Change { get; set; }
    /// <summary>For a wallpaper. Target is the picture, and Count the number of the screen from the left, or null for all screens.</summary>
    public WallpaperFit? Fit { get; set; }
    /// <summary>The name of the printer in Windows. Null is the default printer.</summary>
    public string? Printer { get; set; }
    /// <summary>What changes on the headset. Count is the new value, or <see cref="HeadsetSession.Next"/>.</summary>
    public HeadsetChange? Headset { get; set; }
    /// <summary>What happens in OBS. Target is the scene, sound or source, and Title the scene that the source is in, or empty for the open one.</summary>
    public ObsAction? Obs { get; set; }
    public DiscordAction? Discord { get; set; }
    /// <summary>For OBS, Discord, recording sound, muting a program, and windows that are on top or see-through. Null is the other way than now.</summary>
    public Turn? Turn { get; set; }
    /// <summary>The button of the game controller that is pressed. Ms is how long it is held, like for keys.</summary>
    public GamepadButton? Gamepad { get; set; }
    /// <summary>Which stick moves. Count is how far, in percent, and Ms how long, or null until another step moves it.</summary>
    public GamepadStick? Stick { get; set; }
    public StickWay? Way { get; set; }
    /// <summary>For a screenshot. To is the folder, Text the start of the file's name, and Count the quality of the file.</summary>
    public ShotFormat? SaveAs { get; set; }
    public ShotName? Naming { get; set; }
    /// <summary>Extra spaces, stray marks and broken lines are taken out of the text that was read, see <see cref="ScreenText.Of"/>.</summary>
    public bool? CleanText { get; set; }
    /// <summary>Where the content of a scanned code or the text that was read goes. Null is the clipboard, and for a variable and a file see the settings of <see cref="StepKind.SaveVariable"/>. For dictation, a file is written beside the variable, and null writes none.</summary>
    public SaveTo? SaveTo { get; set; }

    // For recording sound. To is the folder that the recording is saved to.
    /// <summary>For a voice command and dictation, the microphone, which is the one Windows uses when this is null or empty. For recording, the device that is recorded, or whose recording is stopped or paused. Empty is the one Windows uses. Null is what the settings of ClipMacro say, and for stopping and pausing, every recording.</summary>
    public string? Device { get; set; }
    /// <summary>The device is an output, and what it plays is recorded.</summary>
    public bool? Playing { get; set; }
    /// <summary>Pauses a recording that runs, and goes on with one that is paused, instead of stopping it. With Turn.On it only pauses.</summary>
    public bool? Pauses { get; set; }
    /// <summary>What happens to the recording that the step stops. Null, as in the steps of version 0.36 and older, keeps it in the folder of the clips, and it is open in ClipMacro when the person goes there.</summary>
    public ClipAfter? After { get; set; }
    /// <summary>What happens to a screenshot. Null saves it, as in the steps of version 0.48 and older. A recording of the screen is always saved, and SaveAndOpen opens it too.</summary>
    public ShotAfter? Shot { get; set; }
    /// <summary>The ClipMacro or ImageMacro window that opens waits on the taskbar, so that it does not come in front of a game.</summary>
    public bool? OpensMinimized { get; set; }
    /// <summary>Null is a new window for a recording and a tab for a screenshot.</summary>
    public OpenIn? OpenIn { get; set; }
    public SoundFormat? SoundAs { get; set; }
    /// <summary>What is cleaned before the recording is saved, or when it opens in ClipMacro.</summary>
    public List<SoundFix>? Fixes { get; set; }
    /// <summary>The step can stop a recording, or its recording ends by itself, so it matters what is done with it.</summary>
    [JsonIgnore] public bool EndsRecording => Kind is StepKind.Record or StepKind.RecordScreen && Pauses != true && Turn != Core.Turn.On || RecordsFor;
    /// <summary>The step starts a recording that ends by itself after the time in <see cref="Ms"/>.</summary>
    [JsonIgnore] public bool RecordsFor => Kind == StepKind.Record && Pauses != true && Turn == Core.Turn.On && (Ms > 0 || StepNumbers.Any(this, StepNumbers.Ms));

    // Speech, see Talking. Texts are the words to wait for, and Text is what is said aloud or asked.
    /// <summary>The language that the person speaks. Null is English.</summary>
    public VoiceLanguage? Language { get; set; }
    /// <summary>What was dictated is saved in small letters without punctuation, see <see cref="Words.Plain"/>. For dictation, Ms is how long a silence ends it, and TimeoutMs is the time for beginning to speak.</summary>
    public bool? PlainWords { get; set; }
    /// <summary>A space is typed after the dictated text, so that the next one does not join it.</summary>
    public bool? SpaceAfter { get; set; }
    /// <summary>The question is read aloud instead of shown in a window.</summary>
    public bool? Aloud { get; set; }
    /// <summary>The name of the voice that reads a text aloud. Null is the one Windows uses.</summary>
    public string? Voice { get; set; }
    /// <summary>The output where a text is read aloud, or empty for the one Windows uses. Null is the outputs of all sounds.</summary>
    public string? Output { get; set; }

    /// <summary>What a question lets the person choose. For a list, Texts are its lines. For a file, they are the types that can be chosen, such as png, and Arguments is the folder that it opens in. A date or time is saved in the Format, and Color is the one that is there at first.</summary>
    public ChoiceOf? Choice { get; set; }
    /// <summary>A notification comes without a sound.</summary>
    public bool? Silent { get; set; }

    /// <summary>For waiting for a sound: what is listened to, and the sounds. Output is where the person hears them in the settings window.</summary>
    public SoundSettings? Hear { get; set; }

    // Recognizing objects, see ScreenObjects. Texts are the names of the objects to look for, and without them any object will do.
    // Variable gets the number of the objects that were found.
    /// <summary>How sure, in percent, the recognition must be. Null is <see cref="ScreenObjects.UsualSure"/>.</summary>
    public int? Sure { get; set; }
    /// <summary>What is saved of the recognized objects. Null is their names and numbers.</summary>
    public ObjectList? Objects { get; set; }
    /// <summary>Shows what was recognized in a window too, and goes on when it is closed.</summary>
    public bool? Tell { get; set; }

    /// <summary>The name of the branch that a fork starts, or that is waited for or stopped. Null stops the one that the step is in.</summary>
    public string? Branch { get; set; }
    /// <summary>The name of the branch that starts when the time of this step runs out, or what it does fails. Then <see cref="GoOn"/> and <see cref="Label"/> tell about the list that the step is in, and without them only that list ends. Null starts nothing.</summary>
    public string? LateBranch { get; set; }
    /// <summary>The name of the branch that this step can start, or null.</summary>
    [JsonIgnore] public string? Starts => Kind == StepKind.Fork ? Branch : (If ?? this).LateBranch;

    // Variables, see MacroVariables. Text is the value, the calculation or the lines of a data list.
    /// <summary>The name of the variable that the step makes, changes or saves. For a DNS check, the one that gets the IP address, and for an IF with a barcode or QR code, the one that gets its content, or null or empty for none. A battery and a window fill many, which are this name with an ending, see <see cref="MacroVariables.Ends"/>. For a question, the one that gets the answer.</summary>
    public string? Variable { get; set; }
    /// <summary>The name of the variable that gets which of the texts or objects of the step was found, or null for none.</summary>
    public string? FoundVariable { get; set; }
    /// <summary>Steps that find something on the screen put its place in two variables, which are this name with _x and _y after it. Null does not save the place.</summary>
    public string? SpotVariable { get; set; }
    /// <summary>False does not save X and Y, for a step that saves only the area.</summary>
    public bool? SavesSpot { get; set; }
    /// <summary>Saves the area of an object too: the same name with _left, _top, _width and _height after it.</summary>
    public bool? SavesArea { get; set; }
    /// <summary>Which spot of an object X and Y are. Null is where the mouse goes, or the middle when it does not go there.</summary>
    public SpotOn? SavedSpot { get; set; }
    /// <summary>Which one of many objects is saved. Null is the one that <see cref="Which"/> tells.</summary>
    public WhichPlace? SavedWhich { get; set; }
    /// <summary>Calculations with variables that take the place of numbers when the step is played, by the name of the property, such as X. See <see cref="StepNumbers"/>.</summary>
    public Dictionary<string, string>? Numbers { get; set; }
    /// <summary>The same for what is not a number, such as Key or Color. What was chosen by hand stays beside it. See <see cref="StepWords"/>.</summary>
    public Dictionary<string, string>? Words { get; set; }
    /// <summary>The strength of Wi-Fi that is waited for or compared, in percent. Null is without a limit.</summary>
    public int? Least { get; set; }
    public int? Most { get; set; }
    // For scanning Wi-Fi and Bluetooth, see NetworkSteps.
    /// <summary>Each line of the list has everything that is known, with tabs between, instead of only the name.</summary>
    public bool? Details { get; set; }
    /// <summary>Only the networks that Windows has saved or the devices that are paired.</summary>
    public bool? KnownOnly { get; set; }
    /// <summary>Takes what Windows found the last time, instead of waiting for a new scan. Only for Wi-Fi.</summary>
    public bool? LastScan { get; set; }
    /// <summary>Only the networks with this security. Null is any.</summary>
    public WifiSecurity? Security { get; set; }
    /// <summary>The value comes from the clipboard instead of from Text.</summary>
    public bool? FromClipboard { get; set; }
    /// <summary>For a new variable: one that exists keeps its value. For a data list: it goes on from the next line when the macro is played again.</summary>
    public bool? Keep { get; set; }
    /// <summary>Makes the variable, or the file that it is saved to, when it does not exist. Otherwise the macro stops.</summary>
    public bool? CreateMissing { get; set; }
    /// <summary>Adds to the end of the file instead of replacing what is in it.</summary>
    public bool? Append { get; set; }
    /// <summary>A data list starts again after its last line.</summary>
    public bool? StartOver { get; set; }
    /// <summary>For the shortcuts of Office: Target is the program and Text the name of what the shortcut does. The program's window comes to the front first.</summary>
    public bool? ToFront { get; set; }

    /// <summary>The <see cref="Core.Profile.Id"/> of the profile to change to or to look for.</summary>
    public string? Profile { get; set; }
    /// <summary>Whose profile it is: a device, "voice" or "sound" of <see cref="DeviceIds"/>. Null is everything, and empty is not chosen yet. For <see cref="StepKind.IfDevice"/>, the device. For a battery, the device or <see cref="DeviceIds.Computer"/>, and null is any device.</summary>
    public string? Part { get; set; }
    // Clock times, see ClockTime. Text is the time, or for an IF the start, and To is the end. Title is the day of the month or the date,
    // and Target the id of the time zone, or null for the one of the computer.
    /// <summary>The days that the clock time is for. Null is every day.</summary>
    public DaysOf? On { get; set; }
    public List<DayOfWeek>? Weekdays { get; set; }
    /// <summary>The connection that is looked for. Null is the internet.</summary>
    public NetworkKind? Network { get; set; }

    /// <summary>What is measured of the computer. Null is the processor. Count is the percent or the degrees that an IF compares it with.</summary>
    public Load? Load { get; set; }

    /// <summary>What is done to a text, see <see cref="TextWork"/>.</summary>
    public TextChange? Edit { get; set; }
    public bool? MatchCase { get; set; }
    /// <summary>What is looked for in a text is a pattern (a regular expression of .NET).</summary>
    public bool? Pattern { get; set; }
    /// <summary>Everything that fits is saved, each on a line of its own, instead of only the first.</summary>
    public bool? AllMatches { get; set; }
    /// <summary>What is read from or written to an Excel file. Target is the file, Title the sheet, and Arguments the cell or the row.</summary>
    public ExcelPart? Cells { get; set; }
    /// <summary>A REPEAT for each row of an Excel file leaves the first one out, because it has titles.</summary>
    public bool? SkipFirst { get; set; }
    /// <summary>Where a drag with the mouse ends. X and Y are where it begins, and Ms is how long the way takes.</summary>
    public int? ToX { get; set; }
    public int? ToY { get; set; }
    /// <summary>A text that only the same Windows user on the same computer can open, see <see cref="MacroPlayer.Reveal"/>. Backups and exports leave it out.</summary>
    public string? Secret { get; set; }
    /// <summary>What goes along with a message. Null is nothing, and for a file Target is the file.</summary>
    public Attachment? Attach { get; set; }
    /// <summary>An e-mail opens in the person's own e-mail program instead of being sent from their account.</summary>
    public bool? InMailProgram { get; set; }

    /// <summary>The step is not played, and an IF, REPEAT or group not with anything that is inside it. See <see cref="Macro.AsPlayed"/>.</summary>
    public bool? Off { get; set; }
    /// <summary>A debugged macro stops before this step also when it is not played one step at a time.</summary>
    public bool? Breakpoint { get; set; }

    /// <summary>In the editor, whether an IF or REPEAT hides its steps, or a recorded movement its points. Null is the usual way, see <see cref="IsFolded"/>. Playing does not look at it.</summary>
    public bool? Folded { get; set; }
    /// <summary>A recorded movement can have thousands of points, so it is closed until the person opens it.</summary>
    [JsonIgnore] public bool IsFolded => Folded ?? Kind == StepKind.MousePath;

    /// <summary>Left and top of the step's box in Block mode, when the person has moved it. Null is where it goes by itself, see <see cref="MacroMap"/>.</summary>
    public List<int>? BlockAt { get; set; }

    /// <summary>These start a block that ends with an <see cref="StepKind.EndIf"/> step.</summary>
    [JsonIgnore] public bool IsCondition => Kind is StepKind.IfWindow or StepKind.IfWindowActive or StepKind.IfFile or StepKind.IfClipboard or StepKind.IfPixel or StepKind.IfImage or StepKind.IfVariable or StepKind.IfText or StepKind.IfPing or StepKind.IfDns or StepKind.IfAsk or StepKind.IfVoice or StepKind.IfCode or StepKind.IfObject or StepKind.IfProfile or StepKind.IfDevice
        or StepKind.IfProgram or StepKind.IfBattery or StepKind.IfCharging or StepKind.IfNetwork or StepKind.IfIdle or StepKind.IfWifi or StepKind.IfBluetooth or StepKind.IfSignal or StepKind.IfLoad or StepKind.IfTime or StepKind.IfNearWifi or StepKind.IfNearBluetooth;

    public MacroStep Copy()
    {
        var s = (MacroStep)MemberwiseClone();
        if (Shortcut != null) s.Shortcut = [.. Shortcut];
        if (Modifiers != null) s.Modifiers = [.. Modifiers];
        if (Region != null) s.Region = [.. Region];
        if (Texts != null) s.Texts = [.. Texts];
        if (Weekdays != null) s.Weekdays = [.. Weekdays];
        if (Fixes != null) s.Fixes = [.. Fixes];
        if (Numbers != null) s.Numbers = new(Numbers);
        if (Words != null) s.Words = new(Words);
        s.If = If?.Copy();
        s.Hear = Hear?.Copy();
        if (Frame != null) s.Frame = [.. Frame];
        if (Aim != null) s.Aim = [.. Aim];
        if (BlockAt != null) s.BlockAt = [.. BlockAt];
        return s;
    }
}

/// <summary>The shortcut of a macro. It works in every program while the app runs.</summary>
public sealed class MacroHotKey
{
    /// <summary>Key ids, modifiers first.</summary>
    public List<string> Keys { get; set; } = [];
    /// <summary>Repeats until the shortcut is pressed again, instead of playing once.</summary>
    public bool Repeats { get; set; }
    public int RepeatDelayMs { get; set; } = 50;

    public MacroHotKey Copy()
    {
        var k = (MacroHotKey)MemberwiseClone();
        k.Keys = [.. Keys];
        return k;
    }
}

/// <summary>A list of steps that plays at the same time as the first one of its macro.</summary>
public sealed class MacroBranch
{
    /// <summary>Stays the same when the branch is renamed. Steps point to it by its name, as they do with labels.</summary>
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public List<MacroStep> Steps { get; set; } = [];
    /// <summary>Left and top of its Start box in Block mode, when the person has moved it.</summary>
    public List<int>? StartBlockAt { get; set; }
    /// <summary>It starts only from a step. Up to version 0.47 a branch that no step named started together with the macro, and reading such a macro gives it that step.</summary>
    public bool? FromStep { get; set; }

    public MacroBranch Copy() => new() { Id = Id, Name = Name, FromStep = FromStep, Steps = [.. Steps.Select(s => s.Copy())], StartBlockAt = StartBlockAt == null ? null : [.. StartBlockAt] };
}

public sealed class Macro
{
    /// <summary>Buttons point to a macro by this, so it can be renamed.</summary>
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    /// <summary>Id of the folder it is in. Null until one is chosen for it.</summary>
    public string? Folder { get; set; }
    /// <summary>A favourite, which is before the others in its folder.</summary>
    public bool? Starred { get; set; }
    /// <summary>When its name or steps were changed last, in UTC. Null for a macro that has not been changed since version 0.45.</summary>
    public DateTime? Edited { get; set; }
    public List<MacroStep> Steps { get; set; } = [];
    /// <summary>More lists of steps, which play at the same time as Steps. Null when there are none.</summary>
    public List<MacroBranch>? Branches { get; set; }
    /// <summary>Used by buttons that have no choice of their own.</summary>
    public RepeatMode Repeat { get; set; }
    public int RepeatDelayMs { get; set; } = 50;
    /// <summary>The step of the first list that the first round begins from, as if the macro had gone to a label there. Only for playing a part of a macro from the editor.</summary>
    [JsonIgnore] public int StartAt { get; set; }
    /// <summary>Plays the macro from the keyboard. Null until the person gives it one.</summary>
    public MacroHotKey? HotKey { get; set; }
    /// <summary>What starts the macro by itself. Null until the person adds something.</summary>
    public List<MacroEvent>? Events { get; set; }
    /// <summary>Left and top of the Start box in Block mode, when the person has moved it.</summary>
    public List<int>? StartBlockAt { get; set; }

    // Up to version 0.2 a macro was one action with a kind. These are read once and turned into steps.
    [JsonInclude] internal string? Kind { get; set; }
    [JsonInclude] internal string? Text { get; set; }
    [JsonInclude] internal List<string>? Shortcut { get; set; }
    [JsonInclude] internal string? Target { get; set; }
    [JsonInclude] internal string? Arguments { get; set; }
    [JsonInclude] internal MediaAction? Media { get; set; }

    /// <summary>Opening a program, printing a file, making or closing desktops, or Windows asking for administrator rights, over and over is never what someone wants.</summary>
    [JsonIgnore] public bool CanRepeat => AllSteps.All(s => s.Kind is not (StepKind.Launch or StepKind.Url or StepKind.Print or StepKind.PrintWindow) && s is not ({ Kind: StepKind.PowerShell, AsAdmin: true } or { Kind: StepKind.VirtualDesktop, Desktop: DesktopAction.New or DesktopAction.Close }));

    /// <summary>The button stands in for a key or mouse button: down together, up together.</summary>
    [JsonIgnore] public bool HoldsUntilRelease { get; private set; }

    public static Macro Holding(MacroStep down) => new() { HoldsUntilRelease = true, Repeat = RepeatMode.WhileHeld, Steps = [down] };

    /// <summary>What the button plays when it is used in another way. Only while it is played, and never saved.</summary>
    [JsonIgnore] public MacroWays? Ways { get; internal set; }

    /// <summary>The same object again, to be given ways of its own. It still holds its key until the button is let go.</summary>
    internal Macro Copied() => (Macro)MemberwiseClone();

    /// <summary>For a notch of a wheel, which is over at once, so there is nothing to hold.</summary>
    public Macro ForNotch()
    {
        var m = ForTap();
        if (Ways == null) return m;
        m = m.Copied();
        m.Ways = Ways.ForNotch();
        return m;
    }

    /// <summary>For a press that is over already, so there is nothing to hold.</summary>
    internal Macro ForTap()
    {
        if (Repeat is not (RepeatMode.WhileHeld or RepeatMode.Hold)) return this;
        bool tap = HoldsUntilRelease;
        var m = Copy();
        m.Repeat = RepeatMode.Once;
        if (tap) m.Steps[0].Ms = 30;
        return m;
    }

    /// <summary>The name that steps know the first list by.</summary>
    public const string MainBranch = "Main";

    /// <summary>The macro as it is played: steps that are off are empty lines, so that the others keep their numbers. The same one when nothing is off.</summary>
    public Macro AsPlayed()
    {
        if (!AllSteps.Any(s => s.Off == true)) return this;
        var m = (Macro)MemberwiseClone();
        m.Steps = MacroBlocks.Played(Steps);
        m.Branches = Branches?.Select(b => new MacroBranch { Id = b.Id, Name = b.Name, FromStep = b.FromStep, Steps = MacroBlocks.Played(b.Steps), StartBlockAt = b.StartBlockAt }).ToList();
        return m;
    }

    /// <summary>The steps of all branches.</summary>
    [JsonIgnore] public IEnumerable<MacroStep> AllSteps => Branches == null ? Steps : Steps.Concat(Branches.SelectMany(b => b.Steps));

    /// <summary>The lists of steps with their names, the first one first.</summary>
    [JsonIgnore] public IEnumerable<(string Name, List<MacroStep> Steps)> Lists => [(MainBranch, Steps), .. (Branches ?? []).Select(b => (b.Name, b.Steps))];

    /// <summary>The name of a branch that no other one has.</summary>
    public string FreeBranchName()
    {
        for (int i = 1; ; i++) if ($"Branch {i}" is var name && !Lists.Any(l => MacroBlocks.SameLabel(l.Name, name))) return name;
    }

    /// <summary>Whether a Fork step starts the branch, or the time of a step that runs out.</summary>
    public bool StartsByFork(MacroBranch b) => Lists.Any(l => l.Steps != b.Steps && l.Steps.Any(s => s.Starts != null && MacroBlocks.SameLabel(s.Starts, b.Name)));

    /// <summary>A branch of an older version, which starts together with the macro.</summary>
    public bool StartsAlone(MacroBranch b) => b.FromStep != true && !StartsByFork(b);

    /// <summary>The branches that play when the macro does: those that the first list starts, and those that they start.</summary>
    public List<MacroBranch> Reached()
    {
        List<MacroBranch> found = [.. (Branches ?? []).Where(StartsAlone)];
        for (int before = -1; before != found.Count;)
        {
            before = found.Count;
            var names = Steps.Concat(found.SelectMany(b => b.Steps)).Select(s => s.Starts).Where(n => n != null).ToList();
            found.AddRange((Branches ?? []).Where(b => !found.Contains(b) && names.Exists(n => MacroBlocks.SameLabel(n, b.Name))).ToList());
        }
        return found;
    }

    public static string NewId() => Guid.NewGuid().ToString("N");

    /// <summary>Every change of any setting copies all macros in use, so this does not go through text.</summary>
    public Macro Copy()
    {
        var m = (Macro)MemberwiseClone();
        m.Steps = [.. Steps.Select(s => s.Copy())];
        m.Branches = Branches?.Select(b => b.Copy()).ToList();
        m.HotKey = HotKey?.Copy();
        m.Events = Events?.Select(e => e.Copy()).ToList();
        if (StartBlockAt != null) m.StartBlockAt = [.. StartBlockAt];
        if (Shortcut != null) m.Shortcut = [.. Shortcut];
        // A copy plays its steps like any other macro.
        m.HoldsUntilRelease = false;
        return m;
    }

    internal void Repair()
    {
        Id ??= "";
        Name ??= "";
        if (string.IsNullOrEmpty(Folder)) Folder = null;
        if (HotKey != null)
        {
            HotKey.Keys = RecorderSettings.Known(HotKey.Keys);
            HotKey.RepeatDelayMs = Math.Clamp(HotKey.RepeatDelayMs, 10, 60000);
            if (HotKey.Keys.Count == 0) HotKey = null;
        }
        Events?.RemoveAll(e => e == null);
        foreach (var e in Events ?? []) e.Target ??= "";
        if (Events is { Count: 0 }) Events = null;
        Steps = Steps?.Where(s => s != null).ToList() ?? [];
        Branches?.RemoveAll(b => b == null);
        foreach (var b in Branches ?? [])
        {
            if (string.IsNullOrEmpty(b.Id)) b.Id = NewId();
            b.Name ??= "";
            b.Steps = b.Steps?.Where(s => s != null).ToList() ?? [];
        }
        if (Branches is { Count: 0 }) Branches = null;
        // No step could start one without a name.
        foreach (var b in Branches ?? []) if (b.Name.Trim().Length == 0) b.Name = FreeBranchName();
        // The same order as they had before, each on a line of its own at the top.
        Steps.InsertRange(0, [.. (Branches ?? []).Where(StartsAlone).Select(b => new MacroStep { Kind = StepKind.Fork, Branch = b.Name })]);
        foreach (var b in Branches ?? []) b.FromStep = true;
        foreach (var s in AllSteps) s.Hear?.Repair();
        MacroStep? old = Kind switch
        {
            "Text" => new() { Kind = StepKind.Text, Text = Text },
            "Shortcut" => new() { Kind = StepKind.Shortcut, Shortcut = Shortcut },
            "Launch" => new() { Kind = StepKind.Launch, Target = Target, Arguments = Arguments },
            "Media" => new() { Kind = StepKind.Media, Media = Media },
            _ => null
        };
        if (old != null) Steps = [old];
        else if (Kind == "None") Steps = [];
        (Kind, Text, Shortcut, Target, Arguments, Media) = (null, null, null, null, null, null);
    }
}

public sealed class Lighting
{
    public LightEffect Effect { get; set; } = LightEffect.Static;
    /// <summary>Seconds for one full round of a moving effect.</summary>
    public double Seconds { get; set; } = 4;
    public int Brightness { get; set; } = 100;
    /// <summary>Color of every light that has no color of its own.</summary>
    public string BaseColor { get; set; } = "#00A3FF";
    /// <summary>The color of the ring that a pressed key sends out, for the ripple effect.</summary>
    public string RippleColor { get; set; } = "#FFFFFF";
    /// <summary>Seconds that a ring takes to cross the keyboard.</summary>
    public double RippleSeconds { get; set; } = 1.2;
    /// <summary>The other end of a gradient, the drops of rain, the stars, and the top of the bars of music.</summary>
    public string SecondColor { get; set; } = "#FF00C8";
    /// <summary>Colors by key id.</summary>
    public Dictionary<string, string> Keys { get; set; } = [];
    /// <summary>What F1 to F12 show.</summary>
    public KeyMeter Meter { get; set; }
    public string MeterColor { get; set; } = "#3DFF00";
    /// <summary>The key that blinks while the battery of some device is low, or null for none.</summary>
    public string? BatteryKey { get; set; }

    /// <summary>A pressed key sends out something.</summary>
    [JsonIgnore] public bool FollowsKeys => Effect is LightEffect.Ripple or LightEffect.PressWave;

    internal void Repair()
    {
        Keys ??= [];
        Brightness = Math.Clamp(Brightness, 0, 100);
        Seconds = Math.Clamp(Seconds, 0.5, 30);
        RippleSeconds = Math.Clamp(RippleSeconds, 0.3, 5);
        RippleColor ??= "#FFFFFF";
        SecondColor ??= "#FF00C8";
        MeterColor ??= "#3DFF00";
    }
}

public sealed partial class Profile
{
    public string Name { get; set; } = "Default";
    /// <summary>Steps of macros point to a profile by this, so it can be renamed. Null until one does, see <see cref="Config.IdOf"/>.</summary>
    public string? Id { get; set; }
    /// <summary>What the buttons do, by device and then by button. A button that is missing has its default.</summary>
    public Dictionary<string, Dictionary<string, ButtonAction>> Buttons { get; set; } = [];
    public Lighting Lighting { get; set; } = new();

    /// <summary>Read once from settings of version 0.6 and older.</summary>
    [JsonInclude] internal Macro?[]? GKeys { get; set; }

    public Dictionary<string, ButtonAction> ButtonsOf(string device)
    {
        if (DeviceIds.KindOf(device) is var kind && kind != device) return SettingsOf(device).ButtonsOf(kind);
        if (!Buttons.TryGetValue(device, out var b)) Buttons[device] = b = [];
        return b;
    }

    public Profile Copy(string name)
    {
        var p = JsonSerializer.Deserialize(JsonSerializer.Serialize(this, ConfigJson.Default.Profile), ConfigJson.Default.Profile)!;
        (p.Name, p.Id) = (name, null);
        // A program belongs to one profile, and that is the first one.
        (p.Programs, p.OtherPrograms) = ([], false);
        return p;
    }

    internal void Repair()
    {
        Name ??= "Profile";
        Buttons ??= [];
        foreach (string device in Buttons.Keys.ToList())
        {
            Buttons[device] = (Buttons[device] ?? []).Where(b => b.Value != null).ToDictionary();
            foreach (var a in Buttons[device].Values) a.RepairWays();
        }
        Lighting ??= new();
        Lighting.Repair();
        Mouse?.Repair();
        MatLight?.Repair();
        NagaLight?.Repair();
        if (NagaDpi is { } speed) NagaDpi = Naga.Speed(speed);
        Headset?.Repair();
        MxTuning?.Repair();
        WheelTuning?.Repair();
        PedalPoints?.Repair();
        StickMouse?.Repair();
        SameLights?.Repair();
        if (MxDpi is { } dpi) MxDpi = MxMaster4.Speed(dpi);
        RepairPrograms();
        RepairPads();
        RepairDeck();
        RepairFloatingPads();
        RepairTriggers();
        RepairOwn();
    }
}

public sealed partial class Config
{
    /// <summary>Every macro, shared by all devices and profiles.</summary>
    public List<Macro> Macros { get; set; } = [];
    public List<Profile> Profiles { get; set; } = [new()];
    public int Active { get; set; }
    /// <summary>Null until the person chooses.</summary>
    public Keyboards? Keyboard { get; set; }
    /// <summary>Read once from settings of version 0.11 and older.</summary>
    [JsonInclude] internal bool? IsoLayout { get; set; }
    /// <summary>A microphone that is heard on the second output together with the sounds. Empty is what Windows uses, null is none.</summary>
    public string? SoundInput { get; set; }
    /// <summary>Where "Play sound" steps are heard. Empty is what Windows uses.</summary>
    public string SoundOutput { get; set; } = "";
    /// <summary>A second output that plays the same sounds, or null for none.</summary>
    public string? SecondSoundOutput { get; set; }
    [JsonIgnore] public Keyboards KeyboardNow => Keyboard ?? Keyboards.Nordic;
    /// <summary>European keyboards have a tall Enter and one key more than American ones.</summary>
    [JsonIgnore] public bool IsIso => KeyboardNow != Keyboards.UnitedStates;
    /// <summary>The left edge shows only the logos.</summary>
    public bool SmallEdge { get; set; }
    /// <summary>A G27 is switched from its simple mode to the one with a shifter and clutch.</summary>
    public bool WheelFull { get; set; }
    /// <summary>What games take the controller for that macros press.</summary>
    public GamepadLook GamepadLook { get; set; }
    /// <summary>A Steam Controller stops working as a mouse and keyboard while the app uses it.</summary>
    public bool SteamQuiet { get; set; }
    /// <summary>Games see a Steam Controller as a game controller.</summary>
    public bool SteamInGames { get; set; } = true;
    /// <summary>The page shows this controller also while it is off.</summary>
    public ControllerKind? LastController { get; set; }

    /// <summary>The colors of the windows, by the name that the app gives them. Null is the first ones.</summary>
    public string? Theme { get; set; }

    /// <summary>What the log tells, and how big it gets.</summary>
    public LogSettings Log { get; set; } = new();

    /// <summary>Id of the macro that plays when Windows has opened the app, or null for none.</summary>
    public string? StartMacro { get; set; }

    /// <summary>Devices that the person has disabled, so that other programs can use them.</summary>
    public List<string> DevicesOff { get; set; } = [];

    /// <summary>The profile of everything that has none of its own in <see cref="ActiveIn"/>.</summary>
    [JsonIgnore] public Profile Current => Profiles[Active];

    /// <summary>
    /// Loads saved settings. A file that can't be read is kept beside the new one, never overwritten, and the settings of the last good start take its place.
    /// </summary>
    public static Config Load(string path, out string? problem)
    {
        problem = null;
        if (!File.Exists(path)) return Fresh();
        try
        {
            string text = File.ReadAllText(path);
            var c = Parse(text, out bool converted);
            // Older versions can't read the new file, so the last one they wrote stays beside it.
            if (converted) File.Copy(path, $"{path}.before-0.12", true);
            try { SafeFile.Write(GoodCopy(path), text); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } // The app works without the copy too.
            return c;
        }
        catch (Exception e) when (e is JsonException or InvalidDataException)
        {
            string kept = $"{path}.unreadable-{DateTime.Now:yyyyMMdd-HHmmss}";
            File.Copy(path, kept, true);
            try
            {
                if (File.Exists(GoodCopy(path)))
                {
                    var c = Parse(File.ReadAllText(GoodCopy(path)));
                    problem = $"Your saved settings were damaged, so these are the ones from the last time DeviceMacro started without problems. Changes made after that are missing. The damaged file is kept at {kept}";
                    return c;
                }
            }
            catch (Exception x) when (x is JsonException or IOException or UnauthorizedAccessException) { }
            problem = $"Your saved settings could not be read, so this is a fresh start. The old file is kept at {kept}";
            return Fresh();
        }
    }

    /// <summary>The settings as they were at the last start that could read them.</summary>
    internal static string GoodCopy(string path) => path + ".last-good";

    public static Config Fresh() => Parse("{}");
    public static Config Parse(string json) => Parse(json, out _);

    static Config Parse(string json, out bool converted)
    {
        var c = JsonSerializer.Deserialize(json, ConfigJson.Default.Config) ?? throw new InvalidDataException("Empty settings file");
        c.Profiles = c.Profiles?.Where(p => p != null).ToList() ?? [];
        if (c.Profiles.Count == 0) c.Profiles.Add(new());
        c.Macros = c.Macros?.Where(m => m != null).ToList() ?? [];
        foreach (var m in c.Macros)
        {
            m.Repair();
            if (m.Id.Length == 0) m.Id = Macro.NewId();
        }
        foreach (var p in c.Profiles) p.Repair();
        c.RepairTools();
        c.BlackenDeckKeys();
        c.RepairShows();
        c.SoundOutput ??= "";
        c.DevicesOff ??= [];
        c.RepairDevices();
        c.DeviceOrder = [.. (c.DeviceOrder ?? []).Where(d => d != null).Distinct()];
        c.BatteryWarningsOff ??= [];
        c.VoiceInput ??= "";
        c.DeckBrightness = Math.Clamp(c.DeckBrightness, 0, 100);
        c.PadBrightness = Math.Clamp(c.PadBrightness, LeastPadBrightness, 100);
        c.ClipSeconds = Math.Clamp(c.ClipSeconds, 1, 3600);
        if (!ClipRecorder.Rates.Contains(c.ClipRate)) c.ClipRate = ClipRecorder.Rate;
        c.ClipLevel = Math.Clamp(c.ClipLevel, -60, 0);
        c.ClipBoost = Math.Clamp(c.ClipBoost, 0, Boost.Most);
        converted = c.Folders is not { Count: > 0 };
        c.MoveOldMacros();
        if (c.IsoLayout is { } iso) c.Keyboard ??= iso ? Keyboards.Nordic : Keyboards.UnitedStates;
        c.IsoLayout = null;
        c.Log ??= new();
        c.Recorder ??= new();
        c.Recorder.Repair();
        c.ClipKeys ??= new();
        c.ClipKeys.Repair();
        (c.ScreenPartKeys, c.ScreenAllKeys, c.ScreenScrollKeys) = (c.ScreenPartKeys ?? [], c.ScreenAllKeys ?? [], c.ScreenScrollKeys ?? []);
        c.ImageKeys = (c.ImageKeys ?? []).Where(k => k.Value != null).ToDictionary();
        c.VideoKeys = (c.VideoKeys ?? []).Where(k => k.Value != null).ToDictionary();
        c.ImageSizes = (c.ImageSizes ?? []).Where(s => s != null).Distinct().ToList();
        // Tools that had other names in 0.47.0.
        foreach (var (old, now) in new[] { ("Tools: Hand", "Tools: Pan"), ("Tools: Move", "Tools: Move selected pixels"), ("Tools: Move the selection", "Tools: Move selection") })
            if (c.ImageKeys.Remove(old, out string? keys)) c.ImageKeys.TryAdd(now, keys);
        (c.VoiceKeys, c.SoundKeys) = (RecorderSettings.Known(c.VoiceKeys), RecorderSettings.Known(c.SoundKeys));
        c.RepairFolders();
        c.RepairRecent();
        c.RepairTallies();
        c.RepairHome();
        c.Active = Math.Clamp(c.Active, 0, c.Profiles.Count - 1);
        c.RepairActive();
        return c;
    }

    public string ToJson() => JsonSerializer.Serialize(this, ConfigJson.Default.Config);

    public void Save(string path) => SafeFile.Write(path, ToJson());
}

[JsonSourceGenerationOptions(WriteIndented = true, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull, UseStringEnumConverter = true)]
[JsonSerializable(typeof(Config))]
[JsonSerializable(typeof(Profile))]
[JsonSerializable(typeof(Macro))]
[JsonSerializable(typeof(Dictionary<string, string>))]
[JsonSerializable(typeof(PadState))]
[JsonSerializable(typeof(DeckState))]
[JsonSerializable(typeof(FloatState))]
[JsonSerializable(typeof(PadFile))]
[JsonSerializable(typeof(BackupNote))]
[JsonSerializable(typeof(Dictionary<string, List<BatteryPoint>>))]
[JsonSerializable(typeof(OwnTheme))]
[JsonSerializable(typeof(ConnectionSettings))]
internal partial class ConfigJson : JsonSerializerContext;
