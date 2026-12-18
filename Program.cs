using CsAgentTui;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using System.Text;
using Termina.Hosting;
using Termina.Terminal;

if (args.Contains("--help") || args.Contains("-h"))
{
    Console.WriteLine("""
        csagent-tui: full-screen terminal interface for CSAgent.

          csagent-tui [csagent options]     starts "csagent --api" in this folder and opens the interface
          csagent-tui --url <address>       connects to a "csagent --api" that is already running

        The csagent options are passed on: --mem, --model, --endpoint, --mcp-config, --yes...

        --mcp-for <session>=<file>   the MCP file of one session, in place of --mcp-config (repeatable)

        CSAGENT_EXE       path of csagent, when it is neither next to this program nor in the PATH
        CSAGENT_API_KEY   key of the server given with --url, when it has one
        CSAGENT_TUI_MOUSE=off     leave the mouse to the terminal (it selects the text, and the arrows scroll)
        CSAGENT_TUI_THEME         dracula (default), obsidian-code, obsidian, vivid or calm
        CSAGENT_TUI_ALERT=off     no sound when an agent finishes or waits for an answer
        CSAGENT_TUI_HISTORY=off   do not keep the messages sent from one run to the next
        """);
    return 0;
}
if (Console.IsInputRedirected || Console.IsOutputRedirected)
{
    Console.Error.WriteLine("error: csagent-tui needs a terminal (use csagent --prompt in a script)");
    return 2;
}
try { Console.OutputEncoding = Encoding.UTF8; } catch (IOException) { }

Workspace? work = null;
try
{
    var at = Array.IndexOf(args, "--url");
    if (at >= 0)
    {
        if (args.Contains("--mcp-for"))
        {
            Console.Error.WriteLine("error: --mcp-for has no effect with --url: give the MCP options to that server");
            return 2;
        }
        if (at + 1 >= args.Length || !Uri.TryCreate(args[at + 1], UriKind.Absolute, out var url) || url.Scheme is not ("http" or "https"))
        {
            Console.Error.WriteLine("Usage: csagent-tui --url http://localhost:5050");
            return 2;
        }
        work = new(await SessionManager.ConnectAsync(url, Environment.GetEnvironmentVariable("CSAGENT_API_KEY")));
    }
    else
    {
        Console.WriteLine("Starting CSAgent...");
        work = new(await SessionManager.StartAsync(args));
    }

    var builder = Host.CreateEmptyApplicationBuilder(new HostApplicationBuilderSettings());
    // The mouse on: the wheel scrolls, dragging selects, and the arrows are free for the message history.
    // Off: the terminal selects text by itself, and sends the wheel as the arrows.
    var mouse = !IsOff("CSAGENT_TUI_MOUSE");
    builder.Services.AddSingleton(work);
    builder.Services.AddSingleton(new PromptHistory(IsOff("CSAGENT_TUI_HISTORY") ? null : PromptHistory.DefaultPath));
    builder.Services.AddSingleton(new UiOptions(mouse));
    builder.Services.AddSingleton<SystemClipboard>();
    var title = new WindowTitle();
    builder.Services.AddSingleton(title);
    builder.Services.AddSingleton(new Attention { IsOn = !IsOff("CSAGENT_TUI_ALERT") });
    // What Termina would make by itself. The page needs it, to have the whole screen drawn again after a resize.
    var screen = new DiffingTerminal(new AnsiTerminal(useAlternateScreen: false));
    builder.Services.AddSingleton(screen);
    builder.Services.AddSingleton<IAnsiTerminal>(screen);
    TerminaRuntimeOptions runtime = new();
    builder.Services.AddTermina("/", termina =>
    {
        termina.ConfigureRuntime(options =>
        {
            // Raw input is what brings the wheel on Windows.
            options.PreferRawInput = true;
            options.ScrollInputMode = mouse ? ScrollInputMode.LegacyMouseTracking : ScrollInputMode.AlternateScroll;
            options.CtrlCHandlingMode = CtrlCHandlingMode.Disabled;   // the page does it: Ctrl+C also copies
            runtime = options;
        });
        termina.RegisterRoute<ChatPage, ChatViewModel>("/");
    });
    var pointer = new MouseInput(runtime);
    builder.Services.AddSingleton(pointer);
    if (mouse) builder.Services.AddSingleton<Termina.Input.IInputSource>(pointer);
    try
    {
        using var host = builder.Build();
        await host.RunAsync();
    }
    finally
    {
        if (mouse) Console.Out.Write(ChatPage.DragsOff);
        title.Restore();
    }

    await work.StopAsync();
    return 0;
}
catch (StartException ex)
{
    Console.Error.WriteLine($"error: {ex.Message}");
    return 1;
}
finally
{
    work?.Dispose();
}

static bool IsOff(string variable) => Environment.GetEnvironmentVariable(variable)?.Trim().ToLowerInvariant() is "off" or "0" or "false" or "no";
