using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Ghostty.Native;
using Microsoft.UI.Dispatching;

namespace Ghostty.Core;

/// <summary>
/// Owns the libghostty app: global init, configuration, the runtime
/// callbacks and the tick loop. Everything here runs on the UI thread
/// except <see cref="OnWakeup"/>, which only schedules a tick.
/// </summary>
internal static unsafe class GhosttyHost
{
    public static nint App { get; private set; }
    public static nint Config { get; private set; }
    public static DispatcherQueue Dispatcher { get; private set; } = null!;
    public static IReadOnlyList<string> ConfigDiagnostics { get; private set; } = [];

    /// <summary>Raised on the UI thread after the config is replaced.</summary>
    public static event Action? ConfigChanged;

    static readonly Dictionary<nint, ITerminalSurfaceHost> Surfaces = [];
    static int _tickScheduled;

    /// <summary>Delegates for app-level actions, set by the window layer.</summary>
    public static IAppActions Actions { get; set; } = null!;

    /// <summary>ghostty_init with our command line and resources. Used
    /// by the app and by CLI actions (`Ghostty.exe +version`).</summary>
    public static void InitLibrary()
    {
        // Point libghostty at our resources (share\ghostty next to the exe)
        // so shell integration and themes are found. libghostty climbs from
        // the exe path too, but setting this is explicit and cheaper.
        var share = Path.Combine(AppContext.BaseDirectory, "share", "ghostty");
        if (Directory.Exists(share) &&
            string.IsNullOrEmpty(Environment.GetEnvironmentVariable("GHOSTTY_RESOURCES_DIR")))
        {
            Environment.SetEnvironmentVariable("GHOSTTY_RESOURCES_DIR", share);
        }

        // Pass our own command line through so `--key=value` config flags
        // work like they do on macOS (`open -a Ghostty --args ...`).
        var args = Environment.GetCommandLineArgs();
        var ptrs = new nint[args.Length + 1];
        try
        {
            for (int i = 0; i < args.Length; i++) ptrs[i] = Utf8.Alloc(args[i]);
            fixed (nint* argv = ptrs)
            {
                int rc = G.Init((nuint)args.Length, (byte**)argv);
                if (rc != 0) throw new InvalidOperationException($"ghostty_init failed ({rc})");
            }
        }
        finally
        {
            // libghostty keeps its own copy of the command line.
            foreach (var p in ptrs) Utf8.Free(p);
        }
    }

    public static void Initialize(DispatcherQueue dispatcher)
    {
        Dispatcher = dispatcher;
        NativeLayout.Verify();
        InitLibrary();

        // Ownership: _loaded is the config handed to libghostty (kept alive
        // until the next reload). Config is our own clone for queries,
        // replaced on every CONFIG_CHANGE. They are never the same pointer,
        // so each is freed exactly once.
        _loaded = LoadConfig();
        Config = G.ConfigClone(_loaded);

        var rt = new RuntimeConfig
        {
            Userdata = 0,
            // Windows has no primary selection; ClipboardService keeps a
            // private selection buffer instead, like the macOS app.
            SupportsSelectionClipboard = 1,
            WakeupCb = &OnWakeup,
            ActionCb = &OnAction,
            ReadClipboardCb = &OnReadClipboard,
            ConfirmReadClipboardCb = &OnConfirmReadClipboard,
            WriteClipboardCb = &OnWriteClipboard,
            CloseSurfaceCb = &OnCloseSurface,
        };
        App = G.AppNew(&rt, Config);
        if (App == 0) throw new InvalidOperationException(G.LastErrorMessage() ?? "ghostty_app_new failed");
    }

    /// <summary>Load a fresh config from the default files and CLI.</summary>
    static nint LoadConfig()
    {
        var config = G.ConfigNew();
        if (config == 0) throw new InvalidOperationException("ghostty_config_new failed");
        G.ConfigLoadDefaultFiles(config);
        G.ConfigLoadCliArgs(config);
        G.ConfigLoadRecursiveFiles(config);
        G.ConfigFinalize(config);

        var diags = new List<string>();
        uint n = G.ConfigDiagnosticsCount(config);
        for (uint i = 0; i < n; i++)
        {
            var msg = Utf8.FromPtr(G.ConfigGetDiagnostic(config, i));
            if (msg is not null) diags.Add(msg);
        }
        ConfigDiagnostics = diags;
        foreach (var d in diags) Debug.WriteLine($"config: {d}");
        return config;
    }

    /// <summary>Reload the config from disk and apply it everywhere.</summary>
    public static void ReloadConfig()
    {
        // Surfaces may read the config asynchronously, so keep the loaded
        // config alive until the next reload, like the macOS app does.
        var previous = _loaded;
        _loaded = LoadConfig();
        G.AppUpdateConfig(App, _loaded);
        if (previous != 0) G.ConfigFree(previous);
        Reloaded?.Invoke();
    }

    /// <summary>Raised after every reload (ConfigDiagnostics is current).</summary>
    public static event Action? Reloaded;

    /// <summary>The config most recently loaded from disk (owned).</summary>
    static nint _loaded;

    public static void Shutdown()
    {
        if (App != 0)
        {
            G.AppFree(App);
            App = 0;
        }
        if (Config != 0) G.ConfigFree(Config);
        if (_loaded != 0) G.ConfigFree(_loaded);
        Config = 0;
        _loaded = 0;
    }

    public static void Register(nint surface, ITerminalSurfaceHost host) => Surfaces[surface] = host;

    public static void Unregister(nint surface) => Surfaces.Remove(surface);

    public static ITerminalSurfaceHost? Find(nint surface) =>
        Surfaces.TryGetValue(surface, out var h) ? h : null;

    public static IEnumerable<ITerminalSurfaceHost> AllSurfaces => Surfaces.Values;

    /// <summary>Process pending work in libghostty. UI thread only.</summary>
    public static void Tick()
    {
        Interlocked.Exchange(ref _tickScheduled, 0);
        if (App != 0) G.AppTick(App);
    }

    // ---- Config helpers --------------------------------------------------

    public static bool GetBool(string key, bool fallback = false)
    {
        byte v = 0;
        return Get(key, &v) ? v != 0 : fallback;
    }

    /// <summary>An integer or packed-flags option (packed structs come back
    /// as their backing integer).</summary>
    public static uint GetUInt(string key, uint fallback)
    {
        uint v = 0;
        return Get(key, &v) ? v : fallback;
    }

    /// <summary>background-opacity clamped to [0, 1].</summary>
    public static double BackgroundOpacity => Math.Clamp(GetDouble("background-opacity", 1.0), 0.0, 1.0);

    public static double GetDouble(string key, double fallback)
    {
        double v = 0;
        return Get(key, &v) ? v : fallback;
    }

    public static string? GetString(string key)
    {
        nint v = 0;
        return Get(key, &v) ? Utf8.FromPtr(v) : null;
    }

    public static ConfigColor? GetColor(string key)
    {
        ConfigColor c = default;
        return Get(key, &c) ? c : null;
    }

    static bool Get(string key, void* result)
    {
        if (Config == 0) return false;
        var bytes = System.Text.Encoding.UTF8.GetBytes(key);
        fixed (byte* k = bytes) return G.ConfigGet(Config, result, k, (nuint)bytes.Length) != 0;
    }

    // ---- Runtime callbacks ------------------------------------------------

    [UnmanagedCallersOnly]
    static void OnWakeup(nint userdata)
    {
        // Called from any thread. Coalesce: one queued tick is enough.
        if (Interlocked.Exchange(ref _tickScheduled, 1) == 0)
        {
            if (!Dispatcher.TryEnqueue(DispatcherQueuePriority.Normal, Tick))
                Interlocked.Exchange(ref _tickScheduled, 0);
        }
    }

    [UnmanagedCallersOnly]
    static byte OnAction(nint app, Target target, GhosttyActionValue action)
    {
        try
        {
            if (target.Tag == TargetTag.Surface)
            {
                // Actions raised inside ghostty_surface_new (INITIAL_SIZE,
                // SIZE_LIMIT, ...) arrive before Register, so fall back to
                // the surface's userdata (our GCHandle).
                var host = Find(target.Surface);
                if (host is null && Lookup(G.SurfaceUserdata(target.Surface)) is { IsCreating: true } creating)
                    host = creating;
                if (host is null) return 0;
                return host.HandleAction(action) ? (byte)1 : (byte)0;
            }

            return HandleAppAction(action) ? (byte)1 : (byte)0;
        }
        catch (Exception ex)
        {
            Log($"action {action.Tag} failed: {ex}");
            return 0;
        }
    }

    static bool HandleAppAction(GhosttyActionValue a)
    {
        switch (a.Tag)
        {
            case ActionTag.ConfigChange:
                // The app's config changed (e.g. reload). Keep a clone so we
                // can query it.
                var clone = G.ConfigClone(a.P0);
                if (clone != 0)
                {
                    var old = Config;
                    Config = clone;
                    if (old != 0) G.ConfigFree(old);
                    ConfigChanged?.Invoke();
                }
                return true;
            case ActionTag.ReloadConfig:
                ReloadConfig();
                return true;
            case ActionTag.QuitTimer:
                return true;
            default:
                return Actions.HandleAppAction(a);
        }
    }

    [UnmanagedCallersOnly]
    static ClipboardReadResult OnReadClipboard(
        nint userdata, ClipboardKind kind, nint state, byte** mimes, nuint mimeCount, byte list)
    {
        try
        {
            var host = Lookup(userdata);
            if (host is null) return ClipboardReadResult.Unavailable;
            Log($"clipboard read requested ({kind}{(list != 0 ? ", list" : "")})");
            ClipboardService.BeginRead(host, state, list != 0, kind != ClipboardKind.Standard);
            return ClipboardReadResult.Started;
        }
        catch (Exception ex)
        {
            Log($"read clipboard failed: {ex}");
            return ClipboardReadResult.Unavailable;
        }
    }

    [UnmanagedCallersOnly]
    static void OnConfirmReadClipboard(
        nint userdata, ClipboardConfirm* confirm, nint state, ClipboardRequest request)
    {
        try
        {
            var host = Lookup(userdata);
            if (host is null) return;
            ClipboardService.Confirm(host, confirm, state, request);
        }
        catch (Exception ex)
        {
            Log($"confirm clipboard failed: {ex}");
        }
    }

    [UnmanagedCallersOnly]
    static void OnWriteClipboard(
        nint userdata, ClipboardKind kind, ClipboardContent* contents, nuint count, byte confirm)
    {
        try
        {
            ClipboardService.Write(Lookup(userdata), contents, count, confirm != 0, kind != ClipboardKind.Standard);
        }
        catch (Exception ex)
        {
            Log($"write clipboard failed: {ex}");
        }
    }

    [UnmanagedCallersOnly]
    static void OnCloseSurface(nint userdata, byte processAlive)
    {
        try
        {
            var host = Lookup(userdata);
            // Close asynchronously: we're inside a libghostty call.
            if (host is not null)
                Dispatcher.TryEnqueue(() => host.CloseRequested(processAlive != 0));
        }
        catch (Exception ex)
        {
            Log($"close surface failed: {ex}");
        }
    }

    static ITerminalSurfaceHost? Lookup(nint userdata)
    {
        if (userdata == 0) return null;
        return GCHandle.FromIntPtr(userdata).Target as ITerminalSurfaceHost;
    }

    public static void Log(string message)
    {
        Debug.WriteLine(message);
        AppLog.Write(message);
    }
}

/// <summary>A terminal surface hosted by the app (one per split pane).</summary>
internal interface ITerminalSurfaceHost
{
    nint Surface { get; }

    /// <summary>True only while ghostty_surface_new is running for this host.</summary>
    bool IsCreating { get; }
    bool HandleAction(GhosttyActionValue action);
    void CloseRequested(bool processAlive);
    Microsoft.UI.Xaml.XamlRoot? XamlRoot { get; }
}

/// <summary>App-level actions implemented by the window layer.</summary>
internal interface IAppActions
{
    bool HandleAppAction(GhosttyActionValue action);
}
