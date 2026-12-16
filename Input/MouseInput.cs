using System.Threading.Channels;
using R3;
using Termina.Hosting;
using Termina.Input;
using Termina.Platform;

namespace CsAgentTui;

public enum PointerKind { Press, Drag, Release, RightPress }

/// <param name="X">The column, from 0.</param>
public readonly record struct Pointer(PointerKind Kind, int X, int Y);

/// <summary>
/// The keyboard and the mouse. Termina 0.17.1 keeps the wheel only, and drops the presses and the drags: they are
/// read here on their way to it, without changing what it receives.
/// </summary>
public sealed class MouseInput(TerminaRuntimeOptions options) : IInputSource
{
    /// <summary>Called on the input thread.</summary>
    public event Action<Pointer>? Pointed;

    public async Task RunAsync(ChannelWriter<object> writer, CancellationToken cancellationToken)
    {
        using var console = new Tap(PlatformConsoleFactory.Create(options), this);
        console.Initialize();
        await new PlatformInputSource(console, new PlatformInputConfiguration(console.Capabilities.RawInputActive, false))
            .RunAsync(writer, cancellationToken);
    }

    private sealed class Tap(IPlatformConsole inner, MouseInput owner) : IPlatformConsole
    {
        private const int Longest = 24;

        private string _sequence = "";   // from Esc, while it can still be one of those we look for
        private bool _pasting;

        public void Initialize() => inner.Initialize();
        public void Restore() => inner.Restore();
        public (int Width, int Height) GetSize() => inner.GetSize();
        public Observable<ConsoleResizeEvent> Resized => inner.Resized;
        public bool SupportsEventDrivenInput => inner.SupportsEventDrivenInput;
        public TerminalCapabilities Capabilities => inner.Capabilities;
        public void Dispose() => inner.Dispose();

        public async ValueTask<IConsoleInputEvent?> ReadInputAsync(CancellationToken cancellationToken)
        {
            var read = await inner.ReadInputAsync(cancellationToken);
            if (read is ConsoleKeyEvent key) Follow(key.KeyInfo.KeyChar);
            return read;
        }

        private void Follow(char c)
        {
            if (c == '\x1b') { _sequence = "\x1b"; return; }
            if (_sequence.Length == 0) return;
            _sequence += c;
            if (_sequence.Length == 2 ? c != '[' : _sequence.Length > Longest || !(char.IsAsciiDigit(c) || c is ';' or '<' or 'M' or 'm' or '~'))
            {
                _sequence = "";
                return;
            }
            if (c is not ('M' or 'm' or '~')) return;
            var whole = _sequence;
            _sequence = "";
            // A pasted text must not pass for the mouse.
            if (whole == "\x1b[200~") _pasting = true;
            else if (whole == "\x1b[201~") _pasting = false;
            else if (!_pasting && whole.StartsWith("\x1b[<", StringComparison.Ordinal) && c != '~') Report(whole[3..^1].Split(';'), c == 'M');
        }

        // SGR: button;column;row, then M for a press or a move, m for a release.
        private void Report(string[] parts, bool down)
        {
            if (parts.Length != 3 || !int.TryParse(parts[0], out var button) || !int.TryParse(parts[1], out var x) || !int.TryParse(parts[2], out var y)) return;
            if ((button & 64) != 0) return;   // the wheel, which Termina handles
            var moving = (button & 32) != 0;
            PointerKind? kind = (button & 3, down, moving) switch
            {
                (0, true, false) => PointerKind.Press,
                (0, true, true) => PointerKind.Drag,
                (0, false, _) => PointerKind.Release,
                (2, true, false) => PointerKind.RightPress,
                _ => null,
            };
            if (kind is { } what) owner.Pointed?.Invoke(new(what, x - 1, y - 1));
        }
    }
}
