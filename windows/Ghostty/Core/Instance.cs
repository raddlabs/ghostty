using System.Diagnostics;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Ghostty.Native;
using Microsoft.UI.Dispatching;

namespace Ghostty.Core;

/// <summary>
/// Single instance and IPC (#31). The first Ghostty for a user, session and
/// class serves a named pipe. A plain second launch, `+new-window` and
/// `+new-tab` send it a request and exit; the request opens a window or
/// tab in the running instance.
///
/// Which launches join the running instance follows upstream's
/// `gtk-single-instance = detect`: a launch with no arguments (other than
/// `--class`) does; any other argument means custom configuration, which a
/// running instance can't apply, so that launch runs on its own and doesn't
/// serve. An elevated Ghostty never joins or serves. A window opened for a
/// plain launch starts where any new window does (the launcher's directory
/// isn't sent); `+new-window` sends its own `--working-directory`.
///
/// The pipe can run commands (`+new-window -e ...`), so only the current
/// user may open it: the DACL allows only the user's SID and denies network
/// logons, the server claims the name with FILE_FLAG_FIRST_PIPE_INSTANCE,
/// and the client (PipeOptions.CurrentUserOnly) refuses a server owned by
/// anyone else.
/// </summary>
internal static partial class Instance
{
    const string DefaultClass =
#if DEBUG
        "com.mitchellh.ghostty-debug";
#else
        "com.mitchellh.ghostty";
#endif

    static NamedPipeServerStream? _claimed;
    static string? _name;

    /// <summary>The pipe name for an instance class. Pipe names are global,
    /// so they carry the user SID and session to keep instances apart.</summary>
    public static string PipeName(string? klass)
    {
        var sid = WindowsIdentity.GetCurrent().User!.Value;
        var session = Process.GetCurrentProcess().SessionId;
        var cls = string.IsNullOrWhiteSpace(klass) ? DefaultClass : klass.Trim();
        var safe = new StringBuilder();
        foreach (var c in cls) safe.Append(char.IsLetterOrDigit(c) || c is '.' or '-' or '_' ? c : '_');
        return $"ghostty-{sid}-{session}-{safe}";
    }

    /// <summary>The `--class=` value on a command line, if any.</summary>
    public static string? ClassArg(IEnumerable<string> args) =>
        args.LastOrDefault(a => a.StartsWith("--class=", StringComparison.Ordinal))?["--class=".Length..];

    /// <summary>
    /// At startup (before the UI): join a running instance if this launch
    /// should, or claim the instance name. Returns true if the request was
    /// handed to another instance and this process should exit.
    /// </summary>
    public static bool ForwardOrClaim(string[] args)
    {
        // Custom configuration: a separate instance that doesn't serve
        // (like a GApplication launched NON_UNIQUE upstream).
        if (!args.All(a => a.StartsWith("--class=", StringComparison.Ordinal)))
        {
            AppLog.Write("instance: launched with arguments; running on its own");
            return false;
        }

        // An elevated Ghostty neither joins a normal one (the user asked
        // for an admin window) nor serves (a normal process could then run
        // commands as admin through it).
        if (IsElevated())
        {
            AppLog.Write("instance: elevated; running on its own");
            return false;
        }

        _name = PipeName(ClassArg(args));

        // Claim first: when nothing is running this costs nothing, whereas
        // a connect attempt waits out its timeout.
        if (TryClaim(_name)) return false;

        if (Send(_name, new JsonObject { ["action"] = "new_window" }, connectMs: 2000, out var error))
            return true;

        AppLog.Write($"instance: {_name} is claimed but didn't answer ({error}); running on its own");
        _name = null;
        return false;
    }

    static bool IsElevated()
    {
        using var identity = WindowsIdentity.GetCurrent();
        return new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
    }

    static bool TryClaim(string name)
    {
        try
        {
            _claimed = CreateServer(name, first: true);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    static NamedPipeServerStream CreateServer(string name, bool first)
    {
        var user = WindowsIdentity.GetCurrent().User!;
        var security = new PipeSecurity();
        security.SetOwner(user);
        security.AddAccessRule(new PipeAccessRule(user, PipeAccessRights.FullControl, AccessControlType.Allow));
        security.AddAccessRule(new PipeAccessRule(
            new SecurityIdentifier(WellKnownSidType.NetworkSid, null),
            PipeAccessRights.FullControl, AccessControlType.Deny));
        var options = PipeOptions.Asynchronous | (first ? PipeOptions.FirstPipeInstance : 0);
        return NamedPipeServerStreamAcl.Create(name, PipeDirection.InOut,
            NamedPipeServerStream.MaxAllowedServerInstances, PipeTransmissionMode.Byte,
            options, 0, 0, security);
    }

    static NamedPipeServerStream? _serving;

    /// <summary>The pipe being served and its security descriptor (for
    /// tests).</summary>
    public static (string? Name, string? Sddl) Describe()
    {
        var server = _serving;
        string? sddl = null;
        try { sddl = server?.GetAccessControl().GetSecurityDescriptorSddlForm(AccessControlSections.Access | AccessControlSections.Owner); }
        catch (Exception ex) { sddl = "error: " + ex.Message; }
        return (server is null ? null : _name, sddl);
    }

    /// <summary>Serve requests on the UI thread's dispatcher.</summary>
    public static void Serve(DispatcherQueue ui, Func<JsonObject, string?> handle)
    {
        if (_claimed is null || _name is null) return;
        var name = _name;
        var server = _claimed;
        _claimed = null;
        _serving = server;
        _ = Task.Run(async () =>
        {
            while (true)
            {
                try
                {
                    await server.WaitForConnectionAsync();
                    // Open the next instance before handling this one, so a
                    // client never finds the name missing.
                    var next = CreateServer(name, first: false);
                    var current = server;
                    server = next;
                    _serving = next;
                    _ = Task.Run(() => HandleClient(current, ui, handle));
                }
                catch (Exception ex)
                {
                    AppLog.Write($"instance: pipe server stopped: {ex.Message}");
                    return;
                }
            }
        });
        AppLog.Write($"instance: serving {name}");
    }

    static async Task HandleClient(NamedPipeServerStream pipe, DispatcherQueue ui, Func<JsonObject, string?> handle)
    {
        using (pipe)
        {
            try
            {
                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
                var reader = new StreamReader(pipe, new UTF8Encoding(false), leaveOpen: true);
                var line = await reader.ReadLineAsync(cts.Token);
                if (line is null) return;
                string? error;
                if (JsonNode.Parse(line) is not JsonObject request)
                    error = "malformed request";
                else
                {
                    var done = new TaskCompletionSource<string?>();
                    if (!ui.TryEnqueue(() =>
                    {
                        try { done.SetResult(handle(request)); }
                        catch (Exception ex) { done.SetResult(ex.Message); }
                    }))
                        error = "the app is shutting down";
                    else
                        error = await done.Task.WaitAsync(cts.Token);
                }
                var reply = new JsonObject { ["ok"] = error is null };
                if (error is not null) reply["error"] = error;
                var bytes = Encoding.UTF8.GetBytes(reply.ToJsonString() + "\n");
                await pipe.WriteAsync(bytes, cts.Token);
                await pipe.FlushAsync(cts.Token);
            }
            catch (Exception ex)
            {
                AppLog.Write($"instance: request failed: {ex.Message}");
            }
        }
    }

    /// <summary>Send a request to the instance on <paramref name="name"/>
    /// and wait for its reply. False if no instance answered or it
    /// refused (<paramref name="error"/> says why).</summary>
    public static bool Send(string name, JsonObject request, int connectMs, out string? error)
    {
        error = null;
        try
        {
            using var pipe = new NamedPipeClientStream(".", name, PipeDirection.InOut, PipeOptions.CurrentUserOnly);
            try { pipe.Connect(connectMs); }
            catch (TimeoutException) { error = "no running instance"; return false; }

            // The running instance opens the window; let it come to the
            // front (we have foreground rights as the launched process).
            if (GetNamedPipeServerProcessId(pipe.SafePipeHandle.DangerousGetHandle(), out var pid))
                AllowSetForegroundWindow(pid);

            var bytes = Encoding.UTF8.GetBytes(request.ToJsonString() + "\n");
            pipe.Write(bytes);
            pipe.Flush();

            var read = Task.Run(() => new StreamReader(pipe, new UTF8Encoding(false)).ReadLine());
            if (!read.Wait(TimeSpan.FromSeconds(10))) { error = "the running instance didn't answer"; return false; }
            if (read.Result is null || JsonNode.Parse(read.Result) is not JsonObject reply)
            { error = "the running instance closed the connection"; return false; }
            if (reply["ok"]?.GetValue<bool>() == true) return true;
            error = reply["error"]?.GetValue<string>() ?? "refused";
            return false;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            error = ex.Message;
            return false;
        }
    }

    // CLI actions (Ghostty.exe +new-window ...) reach this through
    // libghostty: it parses the action's arguments and calls back here.

    /// <summary>Run the CLI action on the command line and exit.</summary>
    public static unsafe void RunCli()
    {
        AttachConsole(ATTACH_PARENT_PROCESS);
        GhosttyHost.InitLibrary();
        G.CliSetIpcCb(&OnCliIpc);
        G.CliTryAction();
        // No action after all (an unknown `+name` exits with an error).
    }

    [UnmanagedCallersOnly]
    static unsafe byte OnCliIpc(int action, byte* klass, byte** argv, ulong surfaceId)
    {
        try
        {
            var name = PipeName(klass is null ? null : Utf8.FromPtr((nint)klass));
            var args = new JsonArray();
            if (argv is not null)
                for (var a = argv; *a is not null; a++) args.Add((JsonNode?)JsonValue.Create(Utf8.FromPtr((nint)(*a))));
            var request = new JsonObject
            {
                ["action"] = action switch { 0 => "new_window", 1 => "new_tab", 2 => "toggle_quick_terminal", _ => "unknown" },
                ["args"] = args,
                ["surface"] = surfaceId,
            };
            if (Send(name, request, connectMs: 1000, out var error)) return 1;
            Console.Error.WriteLine($"Ghostty: {error}" + (error == "no running instance"
                ? (klass is null ? "." : " with that --class.") : "."));
            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"Ghostty: {ex.Message}");
            return 0;
        }
    }

    const uint ATTACH_PARENT_PROCESS = unchecked((uint)-1);

    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool AttachConsole(uint pid);

    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetNamedPipeServerProcessId(nint pipe, out uint pid);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool AllowSetForegroundWindow(uint pid);
}
