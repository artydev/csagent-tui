using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Termina.Clipboard;

namespace CsAgentTui;

/// <summary>The clipboard: that of Windows directly, and elsewhere through the terminal, which can only write to it.</summary>
public sealed class SystemClipboard(IClipboardService terminal)
{
    public bool Copy(string text) => OperatingSystem.IsWindows() && Windows.Write(text.Replace("\r\n", "\n").Replace("\n", "\r\n")) || terminal.Copy(text);

    public string? Read() => OperatingSystem.IsWindows() ? Windows.Read()?.Replace("\r\n", "\n") : null;

    /// <summary>The picture in the clipboard, or null. It can take a moment: not for the thread of the screen.</summary>
    public PastedImage? ReadImage()
    {
        if (OperatingSystem.IsWindows()) return Windows.ReadImage();
        if (OperatingSystem.IsLinux())
            return Environment.GetEnvironmentVariable("WAYLAND_DISPLAY") is { Length: > 0 }
                ? Run("wl-paste", "--type", "image/png")
                : Run("xclip", "-selection", "clipboard", "-t", "image/png", "-o");
        return null;
    }

    private static PastedImage? Run(string program, params string[] arguments)
    {
        try
        {
            using var process = Process.Start(new ProcessStartInfo(program, arguments) { RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true });
            if (process is null) return null;
            process.ErrorDataReceived += (_, _) => { };
            process.BeginErrorReadLine();
            using var output = new MemoryStream();
            if (!process.StandardOutput.BaseStream.CopyToAsync(output).Wait(TimeSpan.FromSeconds(5))) { process.Kill(); return null; }
            return PastedImage.FromPng(output.ToArray());
        }
        catch (Exception ex) when (ex is Win32Exception or IOException or InvalidOperationException or AggregateException) { return null; }   // not installed
    }

    [SupportedOSPlatform("windows")]
    private static class Windows
    {
        private const uint UnicodeText = 13, Bitmap = 8, Moveable = 2;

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

        public static PastedImage? ReadImage()
        {
            byte[]? png, bitmap = null;
            if (!Open()) return null;
            try
            {
                // Browsers and capture tools often leave the PNG itself. Windows makes the bitmap from any other picture.
                png = Bytes(RegisterClipboardFormatW("PNG")) ?? Bytes(RegisterClipboardFormatW("image/png"));
                if (png is null || PastedImage.FromPng(png) is null) bitmap = Bytes(Bitmap);
            }
            finally { CloseClipboard(); }
            return (png is null ? null : PastedImage.FromPng(png)) ?? (bitmap is null ? null : PastedImage.FromDib(bitmap));
        }

        private static byte[]? Bytes(uint format)
        {
            var memory = format == 0 ? 0 : GetClipboardData(format);
            var size = memory == 0 ? 0 : GlobalSize(memory);
            if (size == 0 || size > 512 * 1024 * 1024) return null;
            var source = GlobalLock(memory);
            if (source == 0) return null;
            try
            {
                var bytes = new byte[(int)size];
                Marshal.Copy(source, bytes, 0, bytes.Length);
                return bytes;
            }
            finally { GlobalUnlock(memory); }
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
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern uint RegisterClipboardFormatW(string name);
        [DllImport("kernel32.dll")] private static extern nuint GlobalSize(nint memory);
        [DllImport("kernel32.dll")] private static extern nint GlobalAlloc(uint flags, nuint bytes);
        [DllImport("kernel32.dll")] private static extern nint GlobalFree(nint memory);
        [DllImport("kernel32.dll")] private static extern nint GlobalLock(nint memory);
        [DllImport("kernel32.dll")] private static extern int GlobalUnlock(nint memory);
    }
}
