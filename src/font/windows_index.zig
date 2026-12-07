//! A process-wide index of the fonts installed on Windows, used by the
//! FreeType font discovery backend (`discovery.Windows`).
//!
//! Windows has no fontconfig, and DirectWrite would mean a second font
//! stack, so we read the font files ourselves. Opening every face for every
//! query was too slow (queries run on the render path), so this index is
//! built once per process and shared by all surfaces:
//!
//!   - Metadata (family names, weight, italic, monospace, color, OS/2 code
//!     pages) for every face, including the named instances of variable
//!     fonts, is read when the index is first used.
//!   - Character coverage is read lazily, all at once, the first time a
//!     codepoint fallback query runs, and cached as sorted ranges.
//!
//! The index is rebuilt when a fonts directory's modification time
//! changes, which is what happens when a font is installed or removed.
const std = @import("std");
const builtin = @import("builtin");
const Allocator = std.mem.Allocator;
const freetype = @import("freetype");
const global = @import("../global.zig");

const log = std.log.scoped(.font_index);
const c = freetype.c;

/// An inclusive range of codepoints.
pub const Range = struct { start: u32, end: u32 };

pub const Entry = struct {
    path: [:0]const u8,
    /// FreeType face index: the face in the file in the low 16 bits and the
    /// named instance (1-based, 0 for none) in the high 16 bits.
    face_index: i32,
    /// FreeType's family name (the typographic family, name ID 16, when the
    /// font has one).
    family: []const u8,
    /// The legacy family name (name ID 1) when it differs, e.g.
    /// "Cascadia Code SemiBold" for a static weight.
    legacy_family: []const u8,
    style: []const u8,
    weight: u16,
    italic: bool,
    monospace: bool,
    color: bool,
    glyph_count: u32,
    /// OS/2 ulCodePageRange1: bits 17-21 mark JIS, GB2312, Wansung, Big5
    /// and Johab support, which we use to prefer CJK faces by locale.
    code_pages: u32,
    /// Sorted, non-overlapping ranges, once loaded.
    coverage: ?[]const Range = null,

    pub fn hasCodepoint(self: *const Entry, cp: u32) bool {
        const ranges = self.coverage orelse return false;
        var lo: usize = 0;
        var hi: usize = ranges.len;
        while (lo < hi) {
            const mid = lo + (hi - lo) / 2;
            const r = ranges[mid];
            if (cp < r.start) {
                hi = mid;
            } else if (cp > r.end) {
                lo = mid + 1;
            } else return true;
        }
        return false;
    }

    pub fn familyMatches(self: *const Entry, family: []const u8) bool {
        return std.ascii.eqlIgnoreCase(self.family, family) or
            (self.legacy_family.len > 0 and std.ascii.eqlIgnoreCase(self.legacy_family, family));
    }
};

pub const Index = struct {
    arena: std.heap.ArenaAllocator,
    entries: []Entry,
    coverage_loaded: bool = false,
    /// Fonts directory modification times when the index was built.
    stamps: [2]u64,
};

var mutex: std.Io.Mutex = .init;
var current: ?*Index = null;

/// Run `f(index, ctx)` with the index locked, building or rebuilding it
/// first if needed. Coverage is loaded first if `need_coverage`.
pub fn with(
    need_coverage: bool,
    ctx: anytype,
    comptime f: fn (*Index, @TypeOf(ctx)) anyerror!void,
) !void {
    mutex.lockUncancelable(global.io());
    defer mutex.unlock(global.io());

    const stamps = dirStamps();
    if (current) |idx| {
        if (!std.mem.eql(u64, &idx.stamps, &stamps)) {
            log.info("fonts changed, rebuilding font index", .{});
            idx.arena.deinit();
            std.heap.page_allocator.destroy(idx);
            current = null;
        }
    }
    if (current == null) current = try build(stamps);
    const idx = current.?;
    if (need_coverage and !idx.coverage_loaded) loadCoverage(idx);
    try f(idx, ctx);
}

var prewarmed: std.atomic.Value(bool) = .init(false);

/// Build the index and load coverage on a background thread, once per
/// process, so the first font-family lookup or glyph fallback doesn't pay
/// for it on the render path.
pub fn prewarm() void {
    if (prewarmed.swap(true, .acq_rel)) return;
    const thread = std.Thread.spawn(.{}, struct {
        fn run() void {
            with(true, {}, struct {
                fn f(_: *Index, _: void) !void {}
            }.f) catch |err| log.warn("font index prewarm failed err={}", .{err});
        }
    }.run, .{}) catch |err| {
        log.warn("failed to start font index prewarm err={}", .{err});
        return;
    };
    thread.detach();
}

/// Free the index (process shutdown, tests).
pub fn deinit() void {
    mutex.lockUncancelable(global.io());
    defer mutex.unlock(global.io());
    if (current) |idx| {
        idx.arena.deinit();
        std.heap.page_allocator.destroy(idx);
        current = null;
    }
}

// ---- Building -----------------------------------------------------------

const FT_FACE_FLAG_FIXED_WIDTH: c_long = 1 << 2;
const FT_FACE_FLAG_COLOR: c_long = 1 << 14;
const FT_STYLE_FLAG_ITALIC: c_long = 1;
const FT_STYLE_FLAG_BOLD: c_long = 2;

fn build(stamps: [2]u64) !*Index {
    const start: std.Io.Timestamp = .now(global.io(), .awake);
    const idx = try std.heap.page_allocator.create(Index);
    errdefer std.heap.page_allocator.destroy(idx);
    idx.* = .{
        .arena = .init(std.heap.page_allocator),
        .entries = &.{},
        .stamps = stamps,
    };
    errdefer idx.arena.deinit();
    const alloc = idx.arena.allocator();

    const lib = try freetype.Library.init();
    defer lib.deinit();

    var list: std.ArrayList(Entry) = .empty;
    var dir_buf: [2][]const u8 = undefined;
    for (fontDirs(alloc, &dir_buf)) |dir_path| {
        var dir = std.Io.Dir.openDirAbsolute(global.io(), dir_path, .{ .iterate = true }) catch continue;
        defer dir.close(global.io());
        var it = dir.iterate();
        while (it.next(global.io()) catch null) |entry| {
            if (entry.kind != .file or !isFontFile(entry.name)) continue;
            const path = try std.fmt.allocPrintSentinel(alloc, "{s}\\{s}", .{ dir_path, entry.name }, 0);
            try addFile(alloc, lib, path, &list);
        }
    }

    idx.entries = try list.toOwnedSlice(alloc);
    log.info("font index built faces={d} time={d}ms", .{ idx.entries.len, msSince(start) });
    return idx;
}

fn addFile(alloc: Allocator, lib: freetype.Library, path: [:0]const u8, list: *std.ArrayList(Entry)) !void {
    const first = lib.initFace(path, 0) catch return;
    const num_faces: i32 = @intCast(@max(1, first.handle.*.num_faces));
    var face_i: i32 = 0;
    while (face_i < num_faces and face_i < 64) : (face_i += 1) {
        const face = if (face_i == 0) first else lib.initFace(path, face_i) catch continue;
        defer face.deinit();
        try addFace(alloc, face, path, face_i, false, list);

        // Named instances of a variable font (e.g. Cascadia Code Bold).
        const instances: i32 = @intCast((face.handle.*.style_flags >> 16) & 0x7fff);
        var inst: i32 = 1;
        while (inst <= instances and inst <= 64) : (inst += 1) {
            const inst_face = lib.initFace(path, (inst << 16) | face_i) catch continue;
            defer inst_face.deinit();
            try addFace(alloc, inst_face, path, (inst << 16) | face_i, true, list);
        }
    }
}

fn addFace(
    alloc: Allocator,
    face: freetype.Face,
    path: [:0]const u8,
    face_index: i32,
    named_instance: bool,
    list: *std.ArrayList(Entry),
) !void {
    const h = face.handle.*;
    const family = if (h.family_name) |f| std.mem.span(f) else return;
    const style: []const u8 = if (h.style_name) |s| std.mem.span(s) else "Regular";

    var weight: u16 = if (h.style_flags & FT_STYLE_FLAG_BOLD != 0) 700 else 400;
    var italic = h.style_flags & FT_STYLE_FLAG_ITALIC != 0;
    var code_pages: u32 = 0;
    if (face.getSfntTable(.os2)) |os2| {
        if (os2.version != 0xffff) {
            if (os2.usWeightClass >= 1 and os2.usWeightClass <= 1000)
                weight = os2.usWeightClass;
            if (os2.fsSelection & 1 != 0) italic = true;
            code_pages = @truncate(os2.ulCodePageRange1);
        }
    }
    // A named instance shares the default instance's OS/2 table, so its
    // weight and slope come from its style name.
    if (named_instance) {
        weight = weightFromStyle(style) orelse weight;
        italic = styleIsItalic(style);
    } else if (weightFromStyle(style)) |w| {
        // Some static fonts have unreliable usWeightClass values.
        if (weight == 400) weight = w;
        if (styleIsItalic(style)) italic = true;
    }

    var legacy_buf: [256]u8 = undefined;
    const legacy = legacyFamily(face, &legacy_buf) orelse "";

    try list.append(alloc, .{
        .path = path,
        .face_index = face_index,
        .family = try alloc.dupe(u8, family),
        .legacy_family = if (legacy.len > 0 and !std.ascii.eqlIgnoreCase(legacy, family))
            try alloc.dupe(u8, legacy)
        else
            "",
        .style = try alloc.dupe(u8, style),
        .weight = weight,
        .italic = italic,
        .monospace = h.face_flags & FT_FACE_FLAG_FIXED_WIDTH != 0,
        .color = h.face_flags & FT_FACE_FLAG_COLOR != 0,
        .glyph_count = @intCast(@max(0, h.num_glyphs)),
        .code_pages = code_pages,
    });
}

/// Name ID 1 (family) in English from the Windows platform, as UTF-8.
fn legacyFamily(face: freetype.Face, buf: []u8) ?[]const u8 {
    const count = face.getSfntNameCount();
    var i: usize = 0;
    while (i < count) : (i += 1) {
        const name = face.getSfntName(i) catch continue;
        if (name.platform_id != 3 or name.name_id != 1) continue;
        if (name.language_id != 0x409) continue;
        if (name.encoding_id != 1 and name.encoding_id != 10) continue;
        // UTF-16BE, ASCII only (family names we match against are ASCII
        // in practice; anything else falls back to FreeType's name).
        const bytes = name.string[0..name.string_len];
        var len: usize = 0;
        var j: usize = 0;
        while (j + 1 < bytes.len and len < buf.len) : (j += 2) {
            const ch: u16 = (@as(u16, bytes[j]) << 8) | bytes[j + 1];
            if (ch > 0x7f) return null;
            buf[len] = @intCast(ch);
            len += 1;
        }
        return buf[0..len];
    }
    return null;
}

fn weightFromStyle(style: []const u8) ?u16 {
    const table = [_]struct { []const u8, u16 }{
        .{ "extralight", 200 }, .{ "ultralight", 200 }, .{ "semilight", 350 },
        .{ "semibold", 600 },   .{ "demibold", 600 },   .{ "extrabold", 800 },
        .{ "ultrabold", 800 },  .{ "thin", 100 },       .{ "hairline", 100 },
        .{ "light", 300 },      .{ "medium", 500 },     .{ "bold", 700 },
        .{ "black", 900 },      .{ "heavy", 900 },      .{ "regular", 400 },
        .{ "book", 400 },       .{ "normal", 400 },
    };
    var lower_buf: [64]u8 = undefined;
    if (style.len > lower_buf.len) return null;
    const lower = std.ascii.lowerString(&lower_buf, style);
    // Ignore spaces/hyphens so "Semi Bold" and "Semi-Bold" match.
    var compact_buf: [64]u8 = undefined;
    var n: usize = 0;
    for (lower) |ch| if (ch != ' ' and ch != '-') {
        compact_buf[n] = ch;
        n += 1;
    };
    const compact = compact_buf[0..n];
    for (table) |t| if (std.mem.indexOf(u8, compact, t[0]) != null) return t[1];
    return null;
}

fn styleIsItalic(style: []const u8) bool {
    return std.ascii.findIgnoreCase(style, "italic") != null or
        std.ascii.findIgnoreCase(style, "oblique") != null;
}

fn isFontFile(name: []const u8) bool {
    return std.ascii.endsWithIgnoreCase(name, ".ttf") or
        std.ascii.endsWithIgnoreCase(name, ".ttc") or
        std.ascii.endsWithIgnoreCase(name, ".otf") or
        std.ascii.endsWithIgnoreCase(name, ".otc");
}

/// %SYSTEMROOT%\Fonts and %LOCALAPPDATA%\Microsoft\Windows\Fonts (per-user
/// installs), when they exist.
fn fontDirs(alloc: Allocator, buf: *[2][]const u8) []const []const u8 {
    var n: usize = 0;
    if (global.environ().getAlloc(alloc, "SYSTEMROOT") catch null) |root| {
        if (std.fmt.allocPrint(alloc, "{s}\\Fonts", .{root}) catch null) |p| {
            buf[n] = p;
            n += 1;
        }
    }
    if (global.environ().getAlloc(alloc, "LOCALAPPDATA") catch null) |local| {
        if (std.fmt.allocPrint(alloc, "{s}\\Microsoft\\Windows\\Fonts", .{local}) catch null) |p| {
            buf[n] = p;
            n += 1;
        }
    }
    return buf[0..n];
}

const WIN32_FILE_ATTRIBUTE_DATA = extern struct {
    dwFileAttributes: u32,
    ftCreationTime: u64 align(4),
    ftLastAccessTime: u64 align(4),
    ftLastWriteTime: u64 align(4),
    nFileSizeHigh: u32,
    nFileSizeLow: u32,
};
extern "kernel32" fn GetFileAttributesExW(
    lpFileName: [*:0]const u16,
    fInfoLevelId: c_int,
    lpFileInformation: *WIN32_FILE_ATTRIBUTE_DATA,
) callconv(.winapi) std.os.windows.BOOL;

/// Modification times of the fonts directories, to detect installs and
/// removals (the equivalent of watching for WM_FONTCHANGE, without needing
/// a window).
fn dirStamps() [2]u64 {
    var stamps: [2]u64 = .{ 0, 0 };
    var arena: std.heap.ArenaAllocator = .init(std.heap.page_allocator);
    defer arena.deinit();
    var buf: [2][]const u8 = undefined;
    for (fontDirs(arena.allocator(), &buf), 0..) |dir, i| {
        const w = std.unicode.wtf8ToWtf16LeAllocZ(arena.allocator(), dir) catch continue;
        var data: WIN32_FILE_ATTRIBUTE_DATA = undefined;
        if (GetFileAttributesExW(w, 0, &data) != .FALSE) stamps[i] = data.ftLastWriteTime;
    }
    return stamps;
}

fn msSince(start: std.Io.Timestamp) i64 {
    const now: std.Io.Timestamp = .now(global.io(), .awake);
    return @intCast(@divTrunc(start.durationTo(now).nanoseconds, std.time.ns_per_ms));
}

// ---- Coverage -------------------------------------------------------------

fn loadCoverage(idx: *Index) void {
    const start: std.Io.Timestamp = .now(global.io(), .awake);
    defer idx.coverage_loaded = true;
    const alloc = idx.arena.allocator();
    const lib = freetype.Library.init() catch return;
    defer lib.deinit();

    var ranges: std.ArrayList(Range) = .empty;
    defer ranges.deinit(std.heap.page_allocator);
    for (idx.entries, 0..) |*e, i| {
        // Named instances share the default instance's character map.
        if (e.face_index >> 16 != 0) {
            if (i > 0 and std.mem.eql(u8, idx.entries[i - 1].path, e.path)) {
                var j = i;
                while (j > 0) : (j -= 1) {
                    const prev = &idx.entries[j - 1];
                    if (!std.mem.eql(u8, prev.path, e.path)) break;
                    if (prev.face_index & 0xffff == e.face_index & 0xffff and prev.face_index >> 16 == 0) {
                        e.coverage = prev.coverage;
                        break;
                    }
                }
                if (e.coverage != null) continue;
            }
        }

        const face = lib.initFace(e.path, e.face_index & 0xffff) catch continue;
        defer face.deinit();
        face.selectCharmap(.unicode) catch continue;

        ranges.clearRetainingCapacity();
        var gindex: c.FT_UInt = 0;
        var cp: c.FT_ULong = c.FT_Get_First_Char(face.handle, &gindex);
        while (gindex != 0) {
            const u: u32 = @intCast(cp);
            if (ranges.items.len > 0 and ranges.items[ranges.items.len - 1].end + 1 == u) {
                ranges.items[ranges.items.len - 1].end = u;
            } else {
                ranges.append(std.heap.page_allocator, .{ .start = u, .end = u }) catch break;
            }
            cp = c.FT_Get_Next_Char(face.handle, cp, &gindex);
        }
        e.coverage = alloc.dupe(Range, ranges.items) catch null;
    }
    log.info("font coverage loaded time={d}ms", .{msSince(start)});
}

// ---- Locale ---------------------------------------------------------------

/// CJK script preference from the user's locale, as an OS/2 code page bit.
pub const CjkPreference = enum(u5) {
    none = 0,
    japanese = 17, // JIS/Japan
    chinese_simplified = 18, // GB2312
    korean = 19, // Wansung
    chinese_traditional = 20, // Big5
};

extern "kernel32" fn GetUserDefaultLocaleName(lpLocaleName: [*]u16, cchLocaleName: c_int) callconv(.winapi) c_int;

pub fn userCjkPreference() CjkPreference {
    var buf: [85]u16 = undefined;
    const n = GetUserDefaultLocaleName(&buf, buf.len);
    if (n < 3) return .none;
    var ascii: [85]u8 = undefined;
    for (buf[0..@intCast(n - 1)], 0..) |ch, i| ascii[i] = if (ch < 0x80) @intCast(ch) else '?';
    return cjkFromLocaleName(ascii[0..@intCast(n - 1)]);
}

fn cjkFromLocaleName(name: []const u8) CjkPreference {
    if (std.ascii.startsWithIgnoreCase(name, "ja")) return .japanese;
    if (std.ascii.startsWithIgnoreCase(name, "ko")) return .korean;
    if (std.ascii.startsWithIgnoreCase(name, "zh")) {
        // zh-TW, zh-HK, zh-MO and zh-Hant-* use traditional characters.
        if (std.ascii.findIgnoreCase(name, "hant") != null or
            std.ascii.endsWithIgnoreCase(name, "-tw") or
            std.ascii.endsWithIgnoreCase(name, "-hk") or
            std.ascii.endsWithIgnoreCase(name, "-mo")) return .chinese_traditional;
        return .chinese_simplified;
    }
    return .none;
}

/// Whether a codepoint is in a script where CJK font choice matters
/// (Han ideographs, kana, Hangul, CJK punctuation and full-width forms).
pub fn isCjk(cp: u32) bool {
    return switch (cp) {
        0x1100...0x11FF, // Hangul Jamo
        0x2E80...0x2FDF, // CJK radicals
        0x3000...0x30FF, // CJK punctuation, Hiragana, Katakana
        0x3100...0x31FF, // Bopomofo, Hangul compat, Katakana ext
        0x3200...0x9FFF, // enclosed CJK, CJK ext A, unified ideographs
        0xAC00...0xD7AF, // Hangul syllables
        0xF900...0xFAFF, // compatibility ideographs
        0xFF00...0xFFEF, // half-width and full-width forms
        0x20000...0x3134F, // ideograph extensions B-G
        => true,
        else => false,
    };
}

/// Whether the face declares support for any CJK code page (OS/2
/// ulCodePageRange1 bits 17-21: JIS, GB2312, Wansung, Big5, Johab).
pub fn isCjkFont(e: *const Entry) bool {
    return e.code_pages & (0b11111 << 17) != 0;
}

pub fn supportsCjk(e: *const Entry, pref: CjkPreference) bool {
    if (pref == .none) return false;
    return e.code_pages & (@as(u32, 1) << @intFromEnum(pref)) != 0;
}

test "weightFromStyle" {
    const t = std.testing;
    try t.expectEqual(@as(?u16, 700), weightFromStyle("Bold"));
    try t.expectEqual(@as(?u16, 700), weightFromStyle("Bold Italic"));
    try t.expectEqual(@as(?u16, 600), weightFromStyle("SemiBold"));
    try t.expectEqual(@as(?u16, 600), weightFromStyle("Semi Bold Italic"));
    try t.expectEqual(@as(?u16, 200), weightFromStyle("ExtraLight"));
    try t.expectEqual(@as(?u16, 300), weightFromStyle("Light"));
    try t.expectEqual(@as(?u16, 400), weightFromStyle("Regular"));
    try t.expectEqual(@as(?u16, null), weightFromStyle("Italic"));
}

test "cjkFromLocaleName" {
    const t = std.testing;
    try t.expectEqual(CjkPreference.japanese, cjkFromLocaleName("ja-JP"));
    try t.expectEqual(CjkPreference.korean, cjkFromLocaleName("ko-KR"));
    try t.expectEqual(CjkPreference.chinese_simplified, cjkFromLocaleName("zh-CN"));
    try t.expectEqual(CjkPreference.chinese_traditional, cjkFromLocaleName("zh-TW"));
    try t.expectEqual(CjkPreference.chinese_traditional, cjkFromLocaleName("zh-Hant-HK"));
    try t.expectEqual(CjkPreference.none, cjkFromLocaleName("en-AU"));
}

test "index: build, lookup and coverage" {
    if (comptime builtin.target.os.tag != .windows) return error.SkipZigTest;
    // Measure a cold build, even if an earlier test built the index.
    deinit();
    defer deinit();

    const Ctx = struct {
        faces: usize = 0,
        arial: usize = 0,
        arial_bold: bool = false,
        has_a: bool = false,
    };
    var ctx: Ctx = .{};
    const t0: std.Io.Timestamp = .now(global.io(), .awake);
    try with(false, &ctx, struct {
        fn f(idx: *Index, x: *Ctx) !void {
            x.faces = idx.entries.len;
            for (idx.entries) |*e| if (e.familyMatches("Arial")) {
                x.arial += 1;
                if (e.weight >= 700 and !e.italic) x.arial_bold = true;
            };
        }
    }.f);
    const build_ms = msSince(t0);
    const t1: std.Io.Timestamp = .now(global.io(), .awake);
    try with(true, &ctx, struct {
        fn f(idx: *Index, x: *Ctx) !void {
            for (idx.entries) |*e| if (e.familyMatches("Arial") and e.hasCodepoint('A')) {
                x.has_a = true;
            };
        }
    }.f);
    const coverage_ms = msSince(t1);
    std.debug.print("\nfont index: {d} faces, build {d}ms, coverage {d}ms, arial faces {d}\n", .{
        ctx.faces, build_ms, coverage_ms, ctx.arial,
    });
    try std.testing.expect(ctx.faces > 50);
    try std.testing.expect(ctx.arial >= 4);
    try std.testing.expect(ctx.arial_bold);
    try std.testing.expect(ctx.has_a);
}
