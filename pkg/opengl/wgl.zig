//! Minimal WGL (Windows OpenGL) context management.
//!
//! Ghostty's OpenGL renderer draws into offscreen framebuffers and
//! exports finished frames to the apprt, so it never presents to a window
//! itself. WGL has no surfaceless mode, though: a context must be created
//! against a device context with a pixel format. Each `Context` therefore
//! owns a hidden message-only-style window that exists only to provide
//! that device context.
//!
//! The context may be made current on any thread (WGL allows this as long
//! as it is current on at most one thread at a time), but `create` and
//! `destroy` must be called on the same thread since the hidden window is
//! owned by the thread that created it.

const std = @import("std");

test parseVersion {
    try std.testing.expectEqual([2]c_int{ 4, 6 }, parseVersion("4.6.0 NVIDIA 560.94").?);
    try std.testing.expectEqual([2]c_int{ 1, 1 }, parseVersion("1.1.0").?);
    try std.testing.expectEqual([2]c_int{ 4, 3 }, parseVersion("4.3").?);
    try std.testing.expect(parseVersion("garbage") == null);
}

const log = std.log.scoped(.opengl_wgl);

const BOOL = c_int;
const UINT = c_uint;
const DWORD = u32;
const WORD = u16;
const BYTE = u8;
const ATOM = WORD;
const LPCWSTR = [*:0]const u16;
const HANDLE = *anyopaque;
const HWND = *opaque {};
const HDC = *opaque {};
const HGLRC = *opaque {};
const HINSTANCE = *opaque {};
const HICON = *opaque {};
const HCURSOR = *opaque {};
const HBRUSH = *opaque {};
const HMENU = *opaque {};
const WPARAM = usize;
const LPARAM = isize;
const LRESULT = isize;
const PROC = *const fn () callconv(.c) void;

const WNDPROC = *const fn (HWND, UINT, WPARAM, LPARAM) callconv(.winapi) LRESULT;

const WNDCLASSEXW = extern struct {
    cbSize: UINT = @sizeOf(WNDCLASSEXW),
    style: UINT = 0,
    lpfnWndProc: WNDPROC,
    cbClsExtra: c_int = 0,
    cbWndExtra: c_int = 0,
    hInstance: ?HINSTANCE = null,
    hIcon: ?HICON = null,
    hCursor: ?HCURSOR = null,
    hbrBackground: ?HBRUSH = null,
    lpszMenuName: ?LPCWSTR = null,
    lpszClassName: LPCWSTR,
    hIconSm: ?HICON = null,
};

const PIXELFORMATDESCRIPTOR = extern struct {
    nSize: WORD = @sizeOf(PIXELFORMATDESCRIPTOR),
    nVersion: WORD = 1,
    dwFlags: DWORD = 0,
    iPixelType: BYTE = 0,
    cColorBits: BYTE = 0,
    cRedBits: BYTE = 0,
    cRedShift: BYTE = 0,
    cGreenBits: BYTE = 0,
    cGreenShift: BYTE = 0,
    cBlueBits: BYTE = 0,
    cBlueShift: BYTE = 0,
    cAlphaBits: BYTE = 0,
    cAlphaShift: BYTE = 0,
    cAccumBits: BYTE = 0,
    cAccumRedBits: BYTE = 0,
    cAccumGreenBits: BYTE = 0,
    cAccumBlueBits: BYTE = 0,
    cAccumAlphaBits: BYTE = 0,
    cDepthBits: BYTE = 0,
    cStencilBits: BYTE = 0,
    cAuxBuffers: BYTE = 0,
    iLayerType: BYTE = 0,
    bReserved: BYTE = 0,
    dwLayerMask: DWORD = 0,
    dwVisibleMask: DWORD = 0,
    dwDamageMask: DWORD = 0,
};

const CS_OWNDC = 0x0020;
const PFD_DRAW_TO_WINDOW = 0x00000004;
const PFD_SUPPORT_OPENGL = 0x00000020;
const PFD_DOUBLEBUFFER = 0x00000001;
const PFD_TYPE_RGBA = 0;
const PFD_MAIN_PLANE = 0;
const ERROR_CLASS_ALREADY_EXISTS = 1410;

const WGL_CONTEXT_MAJOR_VERSION_ARB = 0x2091;
const WGL_CONTEXT_MINOR_VERSION_ARB = 0x2092;
const WGL_CONTEXT_FLAGS_ARB = 0x2094;
const WGL_CONTEXT_PROFILE_MASK_ARB = 0x9126;
const WGL_CONTEXT_CORE_PROFILE_BIT_ARB = 0x00000001;

const PFNWGLCREATECONTEXTATTRIBSARBPROC = *const fn (
    HDC,
    ?HGLRC,
    [*]const c_int,
) callconv(.winapi) ?HGLRC;

extern "kernel32" fn GetModuleHandleW(lpModuleName: ?LPCWSTR) callconv(.winapi) ?HINSTANCE;
extern "kernel32" fn GetLastError() callconv(.winapi) DWORD;

extern "user32" fn RegisterClassExW(*const WNDCLASSEXW) callconv(.winapi) ATOM;
extern "user32" fn DefWindowProcW(HWND, UINT, WPARAM, LPARAM) callconv(.winapi) LRESULT;
extern "user32" fn CreateWindowExW(
    dwExStyle: DWORD,
    lpClassName: LPCWSTR,
    lpWindowName: LPCWSTR,
    dwStyle: DWORD,
    X: c_int,
    Y: c_int,
    nWidth: c_int,
    nHeight: c_int,
    hWndParent: ?HWND,
    hMenu: ?HMENU,
    hInstance: ?HINSTANCE,
    lpParam: ?*anyopaque,
) callconv(.winapi) ?HWND;
extern "user32" fn DestroyWindow(HWND) callconv(.winapi) BOOL;
extern "user32" fn GetDC(?HWND) callconv(.winapi) ?HDC;
extern "user32" fn ReleaseDC(?HWND, HDC) callconv(.winapi) c_int;

extern "gdi32" fn ChoosePixelFormat(HDC, *const PIXELFORMATDESCRIPTOR) callconv(.winapi) c_int;
extern "gdi32" fn SetPixelFormat(HDC, c_int, *const PIXELFORMATDESCRIPTOR) callconv(.winapi) BOOL;

extern "opengl32" fn wglCreateContext(HDC) callconv(.winapi) ?HGLRC;
extern "opengl32" fn wglDeleteContext(HGLRC) callconv(.winapi) BOOL;
extern "opengl32" fn wglMakeCurrent(?HDC, ?HGLRC) callconv(.winapi) BOOL;
extern "opengl32" fn wglGetProcAddress([*:0]const u8) callconv(.winapi) ?PROC;
extern "opengl32" fn glGetString(name: c_uint) callconv(.winapi) ?[*:0]const u8;
extern "kernel32" fn GetEnvironmentVariableA(name: [*:0]const u8, buf: [*]u8, size: DWORD) callconv(.winapi) DWORD;

const GL_VENDOR: c_uint = 0x1F00;
const GL_RENDERER: c_uint = 0x1F01;
const GL_VERSION: c_uint = 0x1F02;

/// A description of the most recent context creation failure, for the
/// host to show the user ("OpenGL 4.3 not available: ..."). Includes the
/// adapter's renderer string when we got far enough to read it. Context
/// creation happens on the app's main thread, like all surface creation.
var failure_buf: [512]u8 = undefined;
var failure_len: usize = 0;

/// The most recent context creation failure, or "" if none.
pub fn lastFailure() []const u8 {
    return failure_buf[0..failure_len];
}

fn setFailure(comptime fmt: []const u8, args: anytype) void {
    const s = std.fmt.bufPrint(&failure_buf, fmt, args) catch failure_buf[0..];
    failure_len = s.len;
    log.err("{s}", .{s});
}

/// "<renderer> (<vendor>), OpenGL <version>" for the current context.
fn describeCurrent(buf: []u8) []const u8 {
    const renderer = if (glGetString(GL_RENDERER)) |p| std.mem.span(p) else "unknown renderer";
    const vendor = if (glGetString(GL_VENDOR)) |p| std.mem.span(p) else "unknown vendor";
    const version = if (glGetString(GL_VERSION)) |p| std.mem.span(p) else "unknown";
    return std.fmt.bufPrint(buf, "{s} ({s}), OpenGL {s}", .{ renderer, vendor, version }) catch buf;
}

/// Parse "major.minor" from the start of a GL_VERSION string.
fn parseVersion(s: []const u8) ?[2]c_int {
    var it = std.mem.tokenizeAny(u8, s, ". ");
    const major = std.fmt.parseInt(c_int, it.next() orelse return null, 10) catch return null;
    const minor = std.fmt.parseInt(c_int, it.next() orelse return null, 10) catch return null;
    return .{ major, minor };
}

/// Debug builds only: GHOSTTY_DEBUG_GL_VERSION=M.m requests that version
/// instead, to exercise the failure path on a machine that has 4.3.
fn debugVersionOverride() ?[2]c_int {
    if (@import("builtin").mode != .debug) return null;
    var buf: [16]u8 = undefined;
    const n = GetEnvironmentVariableA("GHOSTTY_DEBUG_GL_VERSION", &buf, buf.len);
    if (n == 0 or n >= buf.len) return null;
    return parseVersion(buf[0..n]);
}

pub const Error = error{
    RegisterClassFailed,
    CreateWindowFailed,
    GetDCFailed,
    PixelFormatFailed,
    CreateContextFailed,
    MakeCurrentFailed,
    CreateContextAttribsUnsupported,
    VersionTooOld,
};

const class_name = std.unicode.utf8ToUtf16LeStringLiteral("GhosttyWglContext");

fn wndProc(hwnd: HWND, msg: UINT, wparam: WPARAM, lparam: LPARAM) callconv(.winapi) LRESULT {
    return DefWindowProcW(hwnd, msg, wparam, lparam);
}

var registered: std.atomic.Value(bool) = .init(false);

/// Register our window class once. Racing registrations are harmless:
/// the loser gets ERROR_CLASS_ALREADY_EXISTS, which we treat as success.
fn registerClass() bool {
    if (registered.load(.acquire)) return true;
    const wc: WNDCLASSEXW = .{
        .style = CS_OWNDC,
        .lpfnWndProc = &wndProc,
        .hInstance = GetModuleHandleW(null),
        .lpszClassName = class_name,
    };
    if (RegisterClassExW(&wc) == 0 and GetLastError() != ERROR_CLASS_ALREADY_EXISTS) {
        log.err("RegisterClassExW failed err={}", .{GetLastError()});
        return false;
    }
    registered.store(true, .release);
    return true;
}

/// An OpenGL context bound to a hidden window's device context.
pub const Context = struct {
    hwnd: HWND,
    hdc: HDC,
    hglrc: HGLRC,

    /// Create an OpenGL core profile context of at least the given version.
    /// The context is not current on return.
    pub fn create(major_req: c_int, minor_req: c_int) Error!Context {
        failure_len = 0;
        const major, const minor = debugVersionOverride() orelse .{ major_req, minor_req };
        if (!registerClass()) {
            setFailure("could not register the OpenGL window class (error {d})", .{GetLastError()});
            return error.RegisterClassFailed;
        }

        // A hidden, never-shown window. We need a real window (not a
        // message-only window) because GetDC on a message-only window
        // does not give us a DC we can set a pixel format on.
        const hwnd = CreateWindowExW(
            0,
            class_name,
            class_name,
            0,
            0,
            0,
            1,
            1,
            null,
            null,
            GetModuleHandleW(null),
            null,
        ) orelse {
            setFailure("could not create the OpenGL window (error {d})", .{GetLastError()});
            return error.CreateWindowFailed;
        };
        errdefer _ = DestroyWindow(hwnd);

        const hdc = GetDC(hwnd) orelse {
            setFailure("could not get a device context (error {d})", .{GetLastError()});
            return error.GetDCFailed;
        };
        errdefer _ = ReleaseDC(hwnd, hdc);

        // We render into FBOs, so the default framebuffer format is
        // mostly irrelevant, but WGL requires one to be set.
        const pfd: PIXELFORMATDESCRIPTOR = .{
            .dwFlags = PFD_DRAW_TO_WINDOW | PFD_SUPPORT_OPENGL | PFD_DOUBLEBUFFER,
            .iPixelType = PFD_TYPE_RGBA,
            .cColorBits = 32,
            .cAlphaBits = 8,
            .iLayerType = PFD_MAIN_PLANE,
        };
        const format = ChoosePixelFormat(hdc, &pfd);
        if (format == 0 or SetPixelFormat(hdc, format, &pfd) == 0) {
            setFailure("no OpenGL pixel format is available (error {d}); the display driver may not support OpenGL", .{GetLastError()});
            return error.PixelFormatFailed;
        }

        // A legacy context is required to look up the function that can
        // create a modern (core profile) context.
        const legacy = wglCreateContext(hdc) orelse {
            setFailure("could not create an OpenGL context (error {d}); the display driver may not support OpenGL", .{GetLastError()});
            return error.CreateContextFailed;
        };
        defer _ = wglDeleteContext(legacy);
        if (wglMakeCurrent(hdc, legacy) == 0) {
            setFailure("could not activate an OpenGL context (error {d})", .{GetLastError()});
            return error.MakeCurrentFailed;
        }
        defer _ = wglMakeCurrent(null, null);

        // The legacy context tells us which driver we got, e.g. "GDI
        // Generic" (no GPU driver) under some remote and VM sessions.
        var adapter_buf: [256]u8 = undefined;
        const adapter = describeCurrent(&adapter_buf);
        log.info("OpenGL adapter: {s}", .{adapter});

        const create_attribs: PFNWGLCREATECONTEXTATTRIBSARBPROC = @ptrCast(
            wglGetProcAddress("wglCreateContextAttribsARB") orelse {
                setFailure("OpenGL {d}.{d} is required, but the driver only offers {s}", .{ major, minor, adapter });
                return error.CreateContextAttribsUnsupported;
            },
        );

        const attribs = [_]c_int{
            WGL_CONTEXT_MAJOR_VERSION_ARB, major,
            WGL_CONTEXT_MINOR_VERSION_ARB, minor,
            WGL_CONTEXT_PROFILE_MASK_ARB,  WGL_CONTEXT_CORE_PROFILE_BIT_ARB,
            0,
        };
        const hglrc = create_attribs(hdc, null, &attribs) orelse {
            setFailure("OpenGL {d}.{d} is required, but the driver refused it (error 0x{x}). Adapter: {s}", .{
                major, minor, GetLastError(), adapter,
            });
            return error.CreateContextFailed;
        };
        errdefer _ = wglDeleteContext(hglrc);

        // Some drivers hand back a lower version than requested; check
        // here so the failure surfaces at surface creation, not later on
        // the render thread.
        if (wglMakeCurrent(hdc, hglrc) == 0) {
            setFailure("could not activate the OpenGL {d}.{d} context (error {d})", .{ major, minor, GetLastError() });
            return error.MakeCurrentFailed;
        }
        const got = if (glGetString(GL_VERSION)) |p| parseVersion(std.mem.span(p)) else null;
        if (got) |v| if (v[0] < major or (v[0] == major and v[1] < minor)) {
            setFailure("OpenGL {d}.{d} is required, but the driver provides {d}.{d}. Adapter: {s}", .{
                major, minor, v[0], v[1], adapter,
            });
            return error.VersionTooOld;
        };

        return .{ .hwnd = hwnd, .hdc = hdc, .hglrc = hglrc };
    }

    /// Destroy the context and its hidden window. Must be called on the
    /// thread that called `create`, with the context not current on any
    /// other thread.
    pub fn destroy(self: Context) void {
        _ = wglDeleteContext(self.hglrc);
        _ = ReleaseDC(self.hwnd, self.hdc);
        _ = DestroyWindow(self.hwnd);
    }

    /// Make this context current on the calling thread.
    pub fn makeCurrent(self: Context) Error!void {
        if (wglMakeCurrent(self.hdc, self.hglrc) == 0) {
            log.err("wglMakeCurrent failed err={}", .{GetLastError()});
            return error.MakeCurrentFailed;
        }
    }
};

/// Release whatever context is current on the calling thread.
pub fn releaseCurrent() void {
    _ = wglMakeCurrent(null, null);
}
