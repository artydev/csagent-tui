using System.Runtime.InteropServices;

namespace CsAgentTui;

/// <summary>
/// Whether Shift is down. Most terminals send the same code for Enter and for Shift+Enter, so Windows is asked
/// directly. Elsewhere only the terminals that tell the two apart can.
/// </summary>
public static class ShiftKey
{
    private const int Shift = 0x10;

    public static bool IsDown => OperatingSystem.IsWindows() && (GetAsyncKeyState(Shift) & 0x8000) != 0;

    [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int key);
}
