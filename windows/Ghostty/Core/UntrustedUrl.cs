using System.Runtime.InteropServices;
using System.Text;

namespace Ghostty.Core;

/// <summary>apprt.action.OpenUrlKind (ghostty_action_open_url_kind_e).</summary>
internal enum OpenUrlKind { Unknown = 0, Text = 1, Html = 2, Osc8 = 3 }

/// <summary>What to do with a URL from an untrusted source.</summary>
internal abstract record UrlDecision
{
    /// <summary>Open directly: a web or mail URL, or a canonical local path.</summary>
    public sealed record Allow(string Target) : UrlDecision;

    /// <summary>Ask first: a custom scheme dispatches to whatever app registered it.</summary>
    public sealed record Confirm(string Target, string Scheme) : UrlDecision;

    /// <summary>Never open.</summary>
    public sealed record Deny(string Reason) : UrlDecision;
}

/// <summary>
/// Decides whether a URL from terminal output (OSC 8 hyperlinks or detected
/// links) may be handed to the shell. Port of macOS Helpers/UntrustedURL.swift
/// with Windows rules: ShellExecute runs executables, scripts and shortcuts,
/// and resolves UNC and WebDAV paths over the network.
/// </summary>
internal static partial class UntrustedUrl
{
    public const string Malformed = "The target is not an absolute URL with a scheme.";
    public const string UnsafeCharacters = "The target contains invisible or line-breaking characters.";
    public const string InvalidWebUrl = "The web target does not contain a valid host.";
    public const string Inaccessible = "The local target does not exist or is not a regular file or folder.";
    public const string UnsafeFile = "Opening this local target could run code.";
    public const string Remote = "The target is on another computer (a network or WebDAV path).";
    public const string UnsafeScheme = "This kind of link can run code or commands.";

    /// <summary>Classify <paramref name="value"/>. Bare paths (no scheme) are
    /// only accepted when <paramref name="allowBarePath"/> is set, which is
    /// the case for detected links but not for OSC 8 hyperlinks.</summary>
    public static UrlDecision Classify(string value, bool allowBarePath)
    {
        if (string.IsNullOrEmpty(value)) return new UrlDecision.Deny(Malformed);

        // Check before parsing: Uri percent-encodes these, which would hide
        // them from the display while the handler still receives them.
        if (ContainsUnsafeCharacters(value)) return new UrlDecision.Deny(UnsafeCharacters);

        if (IsBarePath(value))
            return allowBarePath ? FileDecision(ExpandHome(value)) : new UrlDecision.Deny(Malformed);

        int colon = value.IndexOf(':');
        if (colon < 2 || !IsScheme(value.AsSpan(0, colon))) return new UrlDecision.Deny(Malformed);
        var scheme = value[..colon].ToLowerInvariant();

        switch (scheme)
        {
            case "http":
            case "https":
                // Reject "https:relative" and other host-less forms.
                if (!Uri.TryCreate(value, UriKind.Absolute, out var web) || string.IsNullOrEmpty(web.Host))
                    return new UrlDecision.Deny(InvalidWebUrl);
                return new UrlDecision.Allow(web.AbsoluteUri);

            case "mailto":
                var address = value[(colon + 1)..].Split('?', 2)[0];
                return address.Length == 0 ? new UrlDecision.Deny(Malformed) : new UrlDecision.Allow(value);

            case "file":
                return FileUrlDecision(value);

            default:
                if (DeniedSchemes.Contains(scheme)) return new UrlDecision.Deny(UnsafeScheme);
                return new UrlDecision.Confirm(value, scheme);
        }
    }

    /// <summary>A single-line form of <paramref name="value"/> for dialogs and
    /// the hover banner: unsafe characters become visible \u{XXXX} escapes.</summary>
    public static string Display(string value)
    {
        var sb = new StringBuilder(value.Length);
        foreach (var rune in value.EnumerateRunes())
        {
            if (IsUnsafe(rune.Value)) sb.Append($"\\u{{{rune.Value:X}}}");
            else sb.Append(rune.ToString());
        }
        return sb.ToString();
    }

    public static bool ContainsUnsafeCharacters(string value)
    {
        foreach (var rune in value.EnumerateRunes())
            if (IsUnsafe(rune.Value)) return true;
        return false;
    }

    static bool IsUnsafe(int c) => c switch
    {
        // C0/C1 controls, including CR, LF and NEL.
        <= 0x1F or (>= 0x7F and <= 0x9F) => true,
        // Directional marks and zero-width characters can reorder or hide text.
        0x061C or (>= 0x200B and <= 0x200F) or (>= 0x202A and <= 0x202E) or (>= 0x2066 and <= 0x2069) => true,
        // Line and paragraph separators.
        0x2028 or 0x2029 => true,
        // Word joiner and BOM.
        0x2060 or 0xFEFF => true,
        _ => false,
    };

    static bool IsScheme(ReadOnlySpan<char> s)
    {
        if (!char.IsAsciiLetter(s[0])) return false;
        foreach (var c in s)
            if (!(char.IsAsciiLetterOrDigit(c) || c is '+' or '-' or '.')) return false;
        return true;
    }

    /// <summary>Drive paths, UNC paths, and home- or root-relative paths.
    /// A one-letter "scheme" is a drive letter, never a URL.</summary>
    static bool IsBarePath(string v) =>
        (v.Length >= 2 && char.IsAsciiLetter(v[0]) && v[1] == ':') ||
        v.StartsWith('\\') || v.StartsWith('/') || v.StartsWith('~') || v.StartsWith('.');

    static string ExpandHome(string v)
    {
        if (v == "~" || v.StartsWith("~/") || v.StartsWith("~\\"))
            return Environment.GetFolderPath(Environment.SpecialFolder.UserProfile) + v[1..];
        return v;
    }

    static UrlDecision FileUrlDecision(string value)
    {
        if (!Uri.TryCreate(value, UriKind.Absolute, out var uri) || !uri.IsFile)
            return new UrlDecision.Deny(Malformed);
        if (uri.Query.Length > 0 || uri.Fragment.Length > 0) return new UrlDecision.Deny(Malformed);

        // An empty host or localhost is this computer; any other host is a
        // network path that ShellExecute would reach over SMB or WebDAV.
        string path;
        if (string.IsNullOrEmpty(uri.Host))
            path = uri.LocalPath;
        else if (uri.Host.Equals("localhost", StringComparison.OrdinalIgnoreCase))
            path = Uri.UnescapeDataString(uri.AbsolutePath).TrimStart('/').Replace('/', '\\');
        else
            return new UrlDecision.Deny(Remote);

        return FileDecision(path);
    }

    static UrlDecision FileDecision(string path)
    {
        path = path.Replace('/', '\\');

        // UNC (\\server\share), WebDAV (\\server@SSL\...), and the device
        // namespaces (\\?\, \\.\) are all refused.
        if (path.StartsWith(@"\\")) return new UrlDecision.Deny(Remote);

        // Only fully qualified drive paths: no relative or drive-relative
        // paths (C:foo), and no alternate data streams (C:\a.txt:stream).
        if (!Path.IsPathFullyQualified(path) || path.IndexOf(':', 2) >= 0)
            return new UrlDecision.Deny(Inaccessible);

        string full;
        try { full = Path.GetFullPath(path); }
        catch { return new UrlDecision.Deny(Malformed); }

        // Classify the object that would actually open: resolve symlinks and
        // junctions, so a harmless-looking name cannot hide an executable or
        // a network target.
        FileSystemInfo? info = Directory.Exists(full) ? new DirectoryInfo(full)
            : File.Exists(full) ? new FileInfo(full) : null;
        if (info is null) return new UrlDecision.Deny(Inaccessible);
        try
        {
            if (info.ResolveLinkTarget(returnFinalTarget: true) is { } target)
            {
                if (target.FullName.StartsWith(@"\\")) return new UrlDecision.Deny(Remote);
                if (!target.Exists) return new UrlDecision.Deny(Inaccessible);
                info = target;
                full = target.FullName;
            }
        }
        catch { return new UrlDecision.Deny(Inaccessible); }

        if (info.Attributes.HasFlag(FileAttributes.Device)) return new UrlDecision.Deny(Inaccessible);

        // A short (8.3) name can carry a different extension from the long
        // name, so check the extension of both spellings.
        var names = new List<string> { full };
        if (LongPath(full) is { } longPath && !longPath.Equals(full, StringComparison.OrdinalIgnoreCase))
            names.Add(longPath);

        foreach (var name in names)
        {
            var leaf = Path.GetFileName(name.TrimEnd('\\'));
            // Shell namespace junctions ("name.{CLSID}") open as virtual folders.
            if (leaf.Contains(".{")) return new UrlDecision.Deny(UnsafeFile);
            var ext = Path.GetExtension(leaf).TrimStart('.').ToLowerInvariant();
            if (ext.Length > 0 && (UnsafeExtensions.Contains(ext) || PathExt().Contains(ext)))
                return new UrlDecision.Deny(UnsafeFile);
        }

        return new UrlDecision.Allow(full);
    }

    static string? LongPath(string path)
    {
        var buffer = new char[1024];
        uint n = GetLongPathNameW(path, buffer, (uint)buffer.Length);
        return n == 0 || n > buffer.Length ? null : new string(buffer, 0, (int)n);
    }

    [LibraryImport("kernel32.dll", StringMarshalling = StringMarshalling.Utf16, SetLastError = true)]
    private static partial uint GetLongPathNameW(string shortPath, [Out] char[] longPath, uint bufferLength);

    /// <summary>Extensions in %PATHEXT% (what the shell treats as runnable).</summary>
    static HashSet<string> PathExt()
    {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var e in (Environment.GetEnvironmentVariable("PATHEXT") ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries))
            set.Add(e.Trim().TrimStart('.'));
        return set;
    }

    /// <summary>
    /// Schemes refused outright: script URLs, and Windows protocol handlers
    /// abused to run code or show attacker-controlled file listings.
    /// </summary>
    static readonly HashSet<string> DeniedSchemes = new(StringComparer.Ordinal)
    {
        "javascript", "vbscript", "data", "shell", "hcp", "its", "mk", "ms-its",
        "ms-msdt", "search", "search-ms", "ms-search", "ms-officecmd",
        "ms-appinstaller", "ms-cxh", "ms-cxh-full", "res",
    };

    /// <summary>
    /// Extensions that run code, install software, change settings, or point
    /// somewhere else when opened. Based on the Windows Attachment Manager's
    /// high-risk list, plus shortcuts, packages, disk images and remote
    /// desktop files. %PATHEXT% is checked as well.
    /// </summary>
    static readonly HashSet<string> UnsafeExtensions = new(StringComparer.Ordinal)
    {
        "ade", "adp", "app", "appcontent-ms", "application", "appinstaller", "appref-ms",
        "appx", "appxbundle", "asp", "aspx", "asx", "bas", "bat", "bgi", "cer", "chm",
        "cmd", "cnt", "com", "cpl", "crt", "csh", "der", "diagcab", "dll", "drv", "exe",
        "fxp", "gadget", "grp", "hlp", "hpj", "hta", "htc", "ica", "img", "inf", "ins",
        "iso", "isp", "its", "jar", "jnlp", "js", "jse", "ksh", "library-ms", "lnk",
        "mad", "maf", "mag", "mam", "maq", "mar", "mas", "mat", "mau", "mav", "maw",
        "mcf", "mda", "mdb", "mde", "mdt", "mdw", "mdz", "msc", "msh", "msh1", "msh2",
        "msh1xml", "msh2xml", "mshxml", "msi", "msix", "msixbundle", "msp", "mst", "msu",
        "ocx", "ops", "osd", "pcd", "pif", "pl", "plg", "ppkg", "prf", "prg",
        "printerexport", "ps1", "ps1xml", "ps2", "ps2xml", "psc1", "psc2", "psd1",
        "psdm1", "psm1", "pst", "py", "pyc", "pyo", "pyw", "pyz", "pyzw", "rdp", "reg",
        "scf", "scr", "sct", "search-ms", "searchconnector-ms", "settingcontent-ms",
        "shb", "shs", "sys", "theme", "themepack", "url", "vb", "vbe", "vbp", "vbs",
        "vhd", "vhdx", "vsmacros", "vsw", "webpnp", "website", "ws", "wsb", "wsc",
        "wsf", "wsh", "xbap", "xll", "xnk",
    };
}
