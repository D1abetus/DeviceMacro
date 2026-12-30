using System.Runtime.CompilerServices;
using DeviceMacro.Core;
using Nefarius.ViGEm.Client;
using Nefarius.ViGEm.Client.Targets;
using Nefarius.ViGEm.Client.Targets.DualShock4;
using Nefarius.ViGEm.Client.Targets.Xbox360;

namespace DeviceMacro.App;

/// <summary>
/// A game controller made with the ViGEmBus driver. Windows has no way of its own to make one.
/// The person installs the driver, and nothing here touches it before a macro needs the controller.
/// </summary>
public static class VigemGamepad
{
    public const string DriverSite = "https://github.com/nefarius/ViGEmBus/releases/latest";

    public static IGamepadLink Open(GamepadLook look)
    {
        if (!OperatingSystem.IsWindows()) throw new InvalidOperationException("The game controller needs Windows.");
        try { return OwnController.Plug(look, () => Plug(look)); }
        catch (Exception e) when (e is not InvalidOperationException)
        {
            // The names, because the library itself may be what did not load.
            throw new InvalidOperationException(e.GetType().Name is "VigemBusNotFoundException"
                ? "The game controller needs the ViGEmBus driver. Get it in Settings > Connections on the home page."
                // Some of the driver's refusals come without a reason, and Windows then calls them a success.
                : e is System.ComponentModel.Win32Exception { NativeErrorCode: 0 } ? look == GamepadLook.Xbox
                    ? "The Xbox 360 controller did not start. Windows may be missing its own driver for it. Choose PlayStation 4 in Settings > Connections on the home page."
                    : "The ViGEmBus driver did not make the game controller. Restart the computer and try again."
                : $"The game controller could not be connected: {(e.GetBaseException() is var b && b.Message.Length > 0 ? b.Message : b.GetType().Name)}", e);
        }
    }

    // Apart, so that the library is loaded only when it is needed.
    [MethodImpl(MethodImplOptions.NoInlining)]
    static IGamepadLink Plug(GamepadLook look)
    {
        var client = new ViGEmClient();
        try { return look == GamepadLook.Xbox ? new Xbox(client) : new PlayStation(client); }
        catch
        {
            client.Dispose();
            throw;
        }
    }

    static byte Depth(double share) => (byte)Math.Round(Math.Clamp(share, 0, 1) * byte.MaxValue);

    sealed class PlayStation : IGamepadLink
    {
        readonly ViGEmClient _client;
        readonly IDualShock4Controller _pad;

        public PlayStation(ViGEmClient client)
        {
            (_client, _pad) = (client, client.CreateDualShock4Controller());
            _pad.AutoSubmitReport = false;
            _pad.Connect();
            Send(new(new HashSet<GamepadButton>(), default, default));
        }

        public void Send(GamepadState s)
        {
            bool On(GamepadButton b) => s.Down.Contains(b);
            _pad.SetButtonState(DualShock4Button.Cross, On(GamepadButton.Cross));
            _pad.SetButtonState(DualShock4Button.Circle, On(GamepadButton.Circle));
            _pad.SetButtonState(DualShock4Button.Square, On(GamepadButton.Square));
            _pad.SetButtonState(DualShock4Button.Triangle, On(GamepadButton.Triangle));
            _pad.SetButtonState(DualShock4Button.ShoulderLeft, On(GamepadButton.L1));
            _pad.SetButtonState(DualShock4Button.ShoulderRight, On(GamepadButton.R1));
            // The triggers have a button and a depth, and games look at either.
            _pad.SetButtonState(DualShock4Button.TriggerLeft, s.LeftTrigger > 0);
            _pad.SetButtonState(DualShock4Button.TriggerRight, s.RightTrigger > 0);
            _pad.SetSliderValue(DualShock4Slider.LeftTrigger, Depth(s.LeftTrigger));
            _pad.SetSliderValue(DualShock4Slider.RightTrigger, Depth(s.RightTrigger));
            _pad.SetButtonState(DualShock4Button.ThumbLeft, On(GamepadButton.L3));
            _pad.SetButtonState(DualShock4Button.ThumbRight, On(GamepadButton.R3));
            _pad.SetButtonState(DualShock4Button.Options, On(GamepadButton.Options));
            _pad.SetButtonState(DualShock4Button.Share, On(GamepadButton.Share));
            _pad.SetButtonState(DualShock4SpecialButton.Ps, On(GamepadButton.Ps));
            _pad.SetButtonState(DualShock4SpecialButton.Touchpad, On(GamepadButton.Touchpad));
            // Opposite arrows cancel each other out.
            int x = (On(GamepadButton.Right) ? 1 : 0) - (On(GamepadButton.Left) ? 1 : 0), y = (On(GamepadButton.Down) ? 1 : 0) - (On(GamepadButton.Up) ? 1 : 0);
            _pad.SetDPadDirection((x, y) switch
            {
                (0, -1) => DualShock4DPadDirection.North, (1, -1) => DualShock4DPadDirection.Northeast, (1, 0) => DualShock4DPadDirection.East, (1, 1) => DualShock4DPadDirection.Southeast,
                (0, 1) => DualShock4DPadDirection.South, (-1, 1) => DualShock4DPadDirection.Southwest, (-1, 0) => DualShock4DPadDirection.West, (-1, -1) => DualShock4DPadDirection.Northwest,
                _ => DualShock4DPadDirection.None
            });
            // 128 is the middle, and up is the small end.
            static byte Axis(double share) => (byte)Math.Clamp(128 + (int)Math.Round(share * 128), 0, 255);
            _pad.SetAxisValue(DualShock4Axis.LeftThumbX, Axis(s.LeftStick.X));
            _pad.SetAxisValue(DualShock4Axis.LeftThumbY, Axis(-s.LeftStick.Y));
            _pad.SetAxisValue(DualShock4Axis.RightThumbX, Axis(s.RightStick.X));
            _pad.SetAxisValue(DualShock4Axis.RightThumbY, Axis(-s.RightStick.Y));
            _pad.SubmitReport();
        }

        public void Dispose()
        {
            try { _pad.Disconnect(); }
            finally { _client.Dispose(); }
        }
    }

    sealed class Xbox : IGamepadLink
    {
        readonly ViGEmClient _client;
        readonly IXbox360Controller _pad;

        public Xbox(ViGEmClient client)
        {
            (_client, _pad) = (client, client.CreateXbox360Controller());
            _pad.AutoSubmitReport = false;
            _pad.Connect();
            Send(new(new HashSet<GamepadButton>(), default, default));
        }

        public void Send(GamepadState s)
        {
            bool On(GamepadButton b) => s.Down.Contains(b);
            _pad.SetButtonState(Xbox360Button.A, On(GamepadButton.Cross));
            _pad.SetButtonState(Xbox360Button.B, On(GamepadButton.Circle));
            _pad.SetButtonState(Xbox360Button.X, On(GamepadButton.Square));
            _pad.SetButtonState(Xbox360Button.Y, On(GamepadButton.Triangle));
            _pad.SetButtonState(Xbox360Button.LeftShoulder, On(GamepadButton.L1));
            _pad.SetButtonState(Xbox360Button.RightShoulder, On(GamepadButton.R1));
            _pad.SetSliderValue(Xbox360Slider.LeftTrigger, Depth(s.LeftTrigger));
            _pad.SetSliderValue(Xbox360Slider.RightTrigger, Depth(s.RightTrigger));
            _pad.SetButtonState(Xbox360Button.LeftThumb, On(GamepadButton.L3));
            _pad.SetButtonState(Xbox360Button.RightThumb, On(GamepadButton.R3));
            _pad.SetButtonState(Xbox360Button.Up, On(GamepadButton.Up));
            _pad.SetButtonState(Xbox360Button.Down, On(GamepadButton.Down));
            _pad.SetButtonState(Xbox360Button.Left, On(GamepadButton.Left));
            _pad.SetButtonState(Xbox360Button.Right, On(GamepadButton.Right));
            _pad.SetButtonState(Xbox360Button.Start, On(GamepadButton.Options));
            // The touchpad is mostly the map or the menu, which Xbox controllers have on Back.
            _pad.SetButtonState(Xbox360Button.Back, On(GamepadButton.Share) || On(GamepadButton.Touchpad));
            _pad.SetButtonState(Xbox360Button.Guide, On(GamepadButton.Ps));
            static short Axis(double share) => (short)Math.Round(share * short.MaxValue);
            _pad.SetAxisValue(Xbox360Axis.LeftThumbX, Axis(s.LeftStick.X));
            _pad.SetAxisValue(Xbox360Axis.LeftThumbY, Axis(s.LeftStick.Y));
            _pad.SetAxisValue(Xbox360Axis.RightThumbX, Axis(s.RightStick.X));
            _pad.SetAxisValue(Xbox360Axis.RightThumbY, Axis(s.RightStick.Y));
            _pad.SubmitReport();
        }

        public void Dispose()
        {
            try { _pad.Disconnect(); }
            finally { _client.Dispose(); }
        }
    }
}
