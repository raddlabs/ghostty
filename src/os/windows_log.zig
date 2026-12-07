//! Windows log sink for libghostty. Log lines go to the debugger
//! (OutputDebugString, visible in DebugView or a debugger) and are appended
//! to %LOCALAPPDATA%\ghostty\logs\ghostty.log.
//!
//! The file is opened with FILE_APPEND_DATA so every WriteFile call is an
//! atomic append; no lock is needed across threads.
const std = @import("std");
const builtin = @import("builtin");

const w = std.os.windows;

const HANDLE = w.HANDLE;
const INVALID_HANDLE_VALUE = w.INVALID_HANDLE_VALUE;

extern "kernel32" fn OutputDebugStringA(lpOutputString: [*:0]const u8) callconv(.winapi) void;
extern "kernel32" fn GetEnvironmentVariableW(
    lpName: [*:0]const u16,
    lpBuffer: ?[*]u16,
    nSize: u32,
) callconv(.winapi) u32;
extern "kernel32" fn CreateDirectoryW(
    lpPathName: [*:0]const u16,
    lpSecurityAttributes: ?*anyopaque,
) callconv(.winapi) w.BOOL;
extern "kernel32" fn CreateFileW(
    lpFileName: [*:0]const u16,
    dwDesiredAccess: u32,
    dwShareMode: u32,
    lpSecurityAttributes: ?*anyopaque,
    dwCreationDisposition: u32,
    dwFlagsAndAttributes: u32,
    hTemplateFile: ?HANDLE,
) callconv(.winapi) HANDLE;
extern "kernel32" fn WriteFile(
    hFile: HANDLE,
    lpBuffer: [*]const u8,
    nNumberOfBytesToWrite: u32,
    lpNumberOfBytesWritten: ?*u32,
    lpOverlapped: ?*anyopaque,
) callconv(.winapi) w.BOOL;
extern "kernel32" fn GetLocalTime(lpSystemTime: *SYSTEMTIME) callconv(.winapi) void;
extern "kernel32" fn GetCurrentThreadId() callconv(.winapi) u32;

const SYSTEMTIME = extern struct {
    wYear: u16,
    wMonth: u16,
    wDayOfWeek: u16,
    wDay: u16,
    wHour: u16,
    wMinute: u16,
    wSecond: u16,
    wMilliseconds: u16,
};

const FILE_APPEND_DATA = 0x0004;
const FILE_SHARE_READ = 0x1;
const FILE_SHARE_WRITE = 0x2;
const FILE_SHARE_DELETE = 0x4;
const OPEN_ALWAYS = 4;
const FILE_ATTRIBUTE_NORMAL = 0x80;

/// 0 = not opened yet, 1 = opening, 2 = ready (handle may be null).
var state: std.atomic.Value(u8) = .init(0);
var file: ?HANDLE = null;

/// Returns the path of the log directory, %LOCALAPPDATA%\ghostty\logs,
/// written into buf (null-terminated). Creates the directories.
pub fn logDir(buf: []u16) ?[:0]const u16 {
    const name = std.unicode.utf8ToUtf16LeStringLiteral("LOCALAPPDATA");
    const n = GetEnvironmentVariableW(name, buf.ptr, @intCast(buf.len));
    if (n == 0 or n >= buf.len) return null;
    var len: usize = n;

    inline for (.{ "\\ghostty", "\\ghostty\\logs" }) |suffix| {
        const s = std.unicode.utf8ToUtf16LeStringLiteral(suffix);
        len = n;
        if (len + s.len + 1 > buf.len) return null;
        @memcpy(buf[len..][0..s.len], s);
        len += s.len;
        buf[len] = 0;
        _ = CreateDirectoryW(buf[0..len :0], null);
    }

    return buf[0..len :0];
}

fn open() ?HANDLE {
    var buf: [512]u16 = undefined;
    const dir = logDir(&buf) orelse return null;
    const file_name = std.unicode.utf8ToUtf16LeStringLiteral("\\ghostty.log");
    if (dir.len + file_name.len + 1 > buf.len) return null;
    @memcpy(buf[dir.len..][0..file_name.len], file_name);
    buf[dir.len + file_name.len] = 0;

    const h = CreateFileW(
        buf[0 .. dir.len + file_name.len :0],
        FILE_APPEND_DATA,
        FILE_SHARE_READ | FILE_SHARE_WRITE | FILE_SHARE_DELETE,
        null,
        OPEN_ALWAYS,
        FILE_ATTRIBUTE_NORMAL,
        null,
    );
    if (h == INVALID_HANDLE_VALUE) return null;

    // Start over once the log grows past 10 MB.
    var size: i64 = 0;
    if (GetFileSizeEx(h, &size) != .FALSE and size > 10 * 1024 * 1024) {
        // Truncate through a second handle; ours must stay append-only so
        // writes from different threads never interleave.
        const t = CreateFileW(
            buf[0 .. dir.len + file_name.len :0],
            0x40000000, // GENERIC_WRITE
            FILE_SHARE_READ | FILE_SHARE_WRITE | FILE_SHARE_DELETE,
            null,
            5, // TRUNCATE_EXISTING
            FILE_ATTRIBUTE_NORMAL,
            null,
        );
        if (t != INVALID_HANDLE_VALUE) _ = CloseHandle(t);
    }
    return h;
}

extern "kernel32" fn GetFileSizeEx(hFile: HANDLE, lpFileSize: *i64) callconv(.winapi) w.BOOL;

fn getFile() ?HANDLE {
    while (true) {
        switch (state.load(.acquire)) {
            2 => return file,
            0 => if (state.cmpxchgStrong(0, 1, .acq_rel, .acquire) == null) {
                file = open();
                state.store(2, .release);
                return file;
            },
            else => std.atomic.spinLoopHint(),
        }
    }
}

/// Write a formatted log line to the debugger and the log file.
pub fn log(
    comptime level: std.log.Level,
    comptime scope: @TypeOf(.EnumLiteral),
    comptime format: []const u8,
    args: anytype,
) void {
    var buf: [4096]u8 = undefined;

    var t: SYSTEMTIME = undefined;
    GetLocalTime(&t);

    const level_txt = comptime level.asText();
    const prefix = if (scope == .default) ": " else "(" ++ @tagName(scope) ++ "): ";

    // Leave room for "\r\n\x00". Truncate long lines.
    const body: []u8 = buf[0 .. buf.len - 3];
    var len = (std.fmt.bufPrint(
        body,
        "{d:0>2}:{d:0>2}:{d:0>2}.{d:0>3} [{d}] " ++ level_txt ++ prefix ++ format,
        .{ t.wHour, t.wMinute, t.wSecond, t.wMilliseconds, GetCurrentThreadId() } ++ args,
    ) catch |err| switch (err) {
        error.NoSpaceLeft => body,
    }).len;
    buf[len] = '\r';
    buf[len + 1] = '\n';
    len += 2;
    buf[len] = 0;

    OutputDebugStringA(buf[0..len :0]);
    if (getFile()) |h| _ = WriteFile(h, &buf, @intCast(len), null, null);
}

extern "kernel32" fn LoadLibraryW(lpLibFileName: [*:0]const u16) callconv(.winapi) ?w.HMODULE;
extern "kernel32" fn GetProcAddress(hModule: w.HMODULE, lpProcName: [*:0]const u8) callconv(.winapi) ?*const anyopaque;
extern "kernel32" fn GetCurrentProcess() callconv(.winapi) HANDLE;
extern "kernel32" fn GetCurrentProcessId() callconv(.winapi) u32;
extern "kernel32" fn CloseHandle(h: HANDLE) callconv(.winapi) w.BOOL;
extern "kernel32" fn GetModuleHandleExW(
    dwFlags: u32,
    lpModuleName: ?*const anyopaque,
    phModule: *?w.HMODULE,
) callconv(.winapi) w.BOOL;
extern "kernel32" fn RtlCaptureStackBackTrace(
    FramesToSkip: u32,
    FramesToCapture: u32,
    BackTrace: [*]?*anyopaque,
    BackTraceHash: ?*u32,
) callconv(.winapi) u16;

const MiniDumpWriteDumpFn = *const fn (
    hProcess: HANDLE,
    ProcessId: u32,
    hFile: HANDLE,
    DumpType: u32,
    ExceptionParam: ?*anyopaque,
    UserStreamParam: ?*anyopaque,
    CallbackParam: ?*anyopaque,
) callconv(.winapi) w.BOOL;

const GENERIC_WRITE = 0x40000000;
const CREATE_ALWAYS = 2;
const MiniDumpWithThreadInfo = 0x1000;
const MiniDumpWithIndirectlyReferencedMemory = 0x40;

var panicking: std.atomic.Value(bool) = .init(false);

/// Called from the panic handler before aborting: logs the message and the
/// return addresses, and writes a minidump to %LOCALAPPDATA%\ghostty\crash.
pub fn panic(msg: []const u8, first_trace_addr: ?usize) void {
    // Only the first panicking thread reports.
    if (panicking.swap(true, .acq_rel)) return;

    log(.err, .panic, "PANIC: {s} (first_trace_addr=0x{x})", .{ msg, first_trace_addr orelse 0 });
    // Log return addresses relative to the DLL base so they can be
    // resolved against ghostty-internal.pdb.
    var module: ?w.HMODULE = null;
    _ = GetModuleHandleExW(0x4 | 0x2, @ptrCast(&panic), &module);
    const base = @intFromPtr(module);
    var frames: [48]?*anyopaque = undefined;
    const n = RtlCaptureStackBackTrace(1, frames.len, &frames, null);
    for (frames[0..n]) |f| {
        const addr = @intFromPtr(f);
        if (addr >= base and base != 0)
            log(.err, .panic, "  at ghostty-internal+0x{x}", .{addr - base})
        else
            log(.err, .panic, "  at 0x{x}", .{addr});
    }

    writeMinidump();
}

fn writeMinidump() void {
    var buf: [512]u16 = undefined;
    const logs = logDir(&buf) orelse return;
    // Replace the trailing "logs" with "crash".
    const crash = std.unicode.utf8ToUtf16LeStringLiteral("crash");
    const base = logs.len - 4;
    @memcpy(buf[base..][0..crash.len], crash);
    var len = base + crash.len;
    buf[len] = 0;
    _ = CreateDirectoryW(buf[0..len :0], null);

    var t: SYSTEMTIME = undefined;
    GetLocalTime(&t);
    var name_buf: [64]u8 = undefined;
    const name = std.fmt.bufPrint(
        &name_buf,
        "\\ghostty-{d}{d:0>2}{d:0>2}-{d:0>2}{d:0>2}{d:0>2}-{d}.dmp",
        .{ t.wYear, t.wMonth, t.wDay, t.wHour, t.wMinute, t.wSecond, GetCurrentProcessId() },
    ) catch return;
    for (name) |ch| {
        if (len + 1 >= buf.len) return;
        buf[len] = ch;
        len += 1;
    }
    buf[len] = 0;

    const dbghelp = LoadLibraryW(std.unicode.utf8ToUtf16LeStringLiteral("dbghelp.dll")) orelse return;
    const proc = GetProcAddress(dbghelp, "MiniDumpWriteDump") orelse return;
    const writeDump: MiniDumpWriteDumpFn = @ptrCast(proc);

    const h = CreateFileW(buf[0..len :0], GENERIC_WRITE, 0, null, CREATE_ALWAYS, FILE_ATTRIBUTE_NORMAL, null);
    if (h == INVALID_HANDLE_VALUE) return;
    defer _ = CloseHandle(h);
    if (writeDump(
        GetCurrentProcess(),
        GetCurrentProcessId(),
        h,
        MiniDumpWithThreadInfo | MiniDumpWithIndirectlyReferencedMemory,
        null,
        null,
        null,
    ) != .FALSE) {
        log(.err, .panic, "wrote crash dump to {f}", .{std.unicode.fmtUtf16Le(buf[0..len])});
    }
}
