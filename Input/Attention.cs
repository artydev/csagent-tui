using System.Runtime.InteropServices;

namespace CsAgentTui;

/// <summary>
/// Calls the user back when an agent has finished, or waits for an answer, and they seem to be elsewhere: the sound of
/// the terminal, and on Windows its button flashing in the taskbar until they come back.
/// </summary>
public sealed class Attention
{
    private static readonly TimeSpan Quiet = TimeSpan.FromSeconds(10), LongQuiet = TimeSpan.FromSeconds(60);

    private long _lastInput = Environment.TickCount64;

    public bool IsOn { get; init; } = true;

    /// <summary>A key or the mouse was used here.</summary>
    public void Seen() => _lastInput = Environment.TickCount64;

    /// <summary>On the thread of the screen: the sound is a character sent to the terminal.</summary>
    public void Call()
    {
        if (!IsOn) return;
        var quiet = TimeSpan.FromMilliseconds(Environment.TickCount64 - _lastInput);
        var window = OperatingSystem.IsWindows() ? Window() : 0;
        var inFront = window != 0 && GetForegroundWindow() == window;
        // In front, it may still be another tab of the terminal that is shown: only a long silence tells.
        if (quiet < (window == 0 ? Quiet : inFront ? LongQuiet : TimeSpan.Zero)) return;
        Console.Out.Write('\a');
        if (window != 0 && !inFront) Flash(window);
    }

    /// <summary>The window of the terminal, or 0. In Windows Terminal, our console has a hidden window that belongs to it.</summary>
    private static nint Window()
    {
        const uint rootOwner = 3;
        var console = GetConsoleWindow();
        var window = console == 0 ? 0 : GetAncestor(console, rootOwner);
        return window != 0 && IsWindowVisible(window) != 0 ? window : 0;
    }

    private static void Flash(nint window)
    {
        const uint taskbar = 2, untilInFront = 12;
        var flash = new FlashInfo { Size = (uint)Marshal.SizeOf<FlashInfo>(), Window = window, Flags = taskbar | untilInFront, Count = 3 };
        FlashWindowEx(ref flash);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct FlashInfo
    {
        public uint Size;
        public nint Window;
        public uint Flags, Count, Timeout;
    }

    [DllImport("kernel32.dll")] private static extern nint GetConsoleWindow();
    [DllImport("user32.dll")] private static extern nint GetAncestor(nint window, uint which);
    [DllImport("user32.dll")] private static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] private static extern int IsWindowVisible(nint window);
    [DllImport("user32.dll")] private static extern int FlashWindowEx(ref FlashInfo flash);
}
