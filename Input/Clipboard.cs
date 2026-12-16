using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Termina.Clipboard;

namespace CsAgentTui;

/// <summary>The clipboard: that of Windows directly, and elsewhere through the terminal, which can only write to it.</summary>
public sealed class SystemClipboard(IClipboardService terminal)
{
    public bool Copy(string text) => OperatingSystem.IsWindows() && Windows.Write(text.Replace("\r\n", "\n").Replace("\n", "\r\n")) || terminal.Copy(text);

    public string? Read() => OperatingSystem.IsWindows() ? Windows.Read()?.Replace("\r\n", "\n") : null;

    [SupportedOSPlatform("windows")]
    private static class Windows
    {
        private const uint UnicodeText = 13, Moveable = 2;

        public static bool Write(string text)
        {
            if (!Open()) return false;
            try
            {
                EmptyClipboard();
                var memory = GlobalAlloc(Moveable, (nuint)((text.Length + 1) * sizeof(char)));
                if (memory == 0) return false;
                var target = GlobalLock(memory);
                if (target == 0) { GlobalFree(memory); return false; }
                Marshal.Copy((text + '\0').ToCharArray(), 0, target, text.Length + 1);
                GlobalUnlock(memory);
                // The memory belongs to Windows from now on, unless it is refused.
                if (SetClipboardData(UnicodeText, memory) != 0) return true;
                GlobalFree(memory);
                return false;
            }
            finally { CloseClipboard(); }
        }

        public static string? Read()
        {
            if (!Open()) return null;
            try
            {
                var memory = GetClipboardData(UnicodeText);
                var source = memory == 0 ? 0 : GlobalLock(memory);
                if (source == 0) return null;
                try { return Marshal.PtrToStringUni(source); }
                finally { GlobalUnlock(memory); }
            }
            finally { CloseClipboard(); }
        }

        // Another program may be using it for an instant.
        private static bool Open()
        {
            for (var i = 0; i < 5; i++)
            {
                if (OpenClipboard(0) != 0) return true;
                Thread.Sleep(10);
            }
            return false;
        }

        [DllImport("user32.dll")] private static extern int OpenClipboard(nint owner);
        [DllImport("user32.dll")] private static extern int CloseClipboard();
        [DllImport("user32.dll")] private static extern int EmptyClipboard();
        [DllImport("user32.dll")] private static extern nint GetClipboardData(uint format);
        [DllImport("user32.dll")] private static extern nint SetClipboardData(uint format, nint memory);
        [DllImport("kernel32.dll")] private static extern nint GlobalAlloc(uint flags, nuint bytes);
        [DllImport("kernel32.dll")] private static extern nint GlobalFree(nint memory);
        [DllImport("kernel32.dll")] private static extern nint GlobalLock(nint memory);
        [DllImport("kernel32.dll")] private static extern int GlobalUnlock(nint memory);
    }
}
