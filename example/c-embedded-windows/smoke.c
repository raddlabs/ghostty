// Headless smoke test for the libghostty embedded API on Windows.
//
// Loads ghostty-internal.dll, creates an app and one surface with the
// Windows platform, waits for GHOSTTY_ACTION_RENDER, takes a frame and
// checks its size, format and orientation. Exit code 0 means success.
//
// Build: zig cc -O1 -o smoke.exe smoke.c -I../../include
// Run:   smoke.exe <path to ghostty-internal.dll>
#define WIN32_LEAN_AND_MEAN
#include <windows.h>
#include <stdio.h>
#include <string.h>

#include "ghostty.h"

#define FNS(X)                         \
  X(ghostty_init)                      \
  X(ghostty_config_new)                \
  X(ghostty_config_load_cli_args)      \
  X(ghostty_config_finalize)           \
  X(ghostty_config_diagnostics_count)  \
  X(ghostty_config_free)               \
  X(ghostty_app_new)                   \
  X(ghostty_app_tick)                  \
  X(ghostty_app_free)                  \
  X(ghostty_surface_config_new)        \
  X(ghostty_surface_new)               \
  X(ghostty_surface_free)              \
  X(ghostty_surface_set_size)          \
  X(ghostty_surface_set_content_scale) \
  X(ghostty_surface_set_focus)         \
  X(ghostty_surface_draw)              \
  X(ghostty_surface_text)              \
  X(ghostty_surface_take_frame)        \
  X(ghostty_frame_free)

#define DECL(name) static __typeof__(&name) p_##name;
FNS(DECL)

static HANDLE wake_event;
static volatile LONG render_count;

static void wakeup_cb(void* ud) {
  (void)ud;
  SetEvent(wake_event);
}

static bool action_cb(ghostty_app_t app, ghostty_target_s target,
                      ghostty_action_s action) {
  (void)app;
  (void)target;
  if (action.tag == GHOSTTY_ACTION_RENDER) {
    InterlockedIncrement(&render_count);
    return true;
  }
  return false;
}

static ghostty_clipboard_read_result_e read_clipboard_cb(
    void* ud, ghostty_clipboard_e c, void* state,
    const char* const* mimes, size_t n, bool confirmed) {
  (void)ud; (void)c; (void)state; (void)mimes; (void)n; (void)confirmed;
  return 0;
}

static void confirm_read_clipboard_cb(void* ud,
                                      const ghostty_clipboard_confirm_s* c,
                                      void* state,
                                      ghostty_clipboard_request_e r) {
  (void)ud; (void)c; (void)state; (void)r;
}

static void write_clipboard_cb(void* ud, ghostty_clipboard_e c,
                               const ghostty_clipboard_content_s* content,
                               size_t n, bool confirm) {
  (void)ud; (void)c; (void)content; (void)n; (void)confirm;
}

#define CHECK(cond, ...)                         \
  do {                                           \
    if (!(cond)) {                               \
      fprintf(stderr, "FAIL %s:%d: ", __FILE__, __LINE__); \
      fprintf(stderr, __VA_ARGS__);              \
      fprintf(stderr, "\n");                     \
      return 1;                                  \
    }                                            \
  } while (0)

// Pump messages and tick the app until a new render arrives or timeout.
static bool wait_render(ghostty_app_t app, LONG after, DWORD timeout_ms) {
  DWORD start = GetTickCount();
  while (GetTickCount() - start < timeout_ms) {
    MsgWaitForMultipleObjects(1, &wake_event, FALSE, 50, QS_ALLINPUT);
    MSG msg;
    while (PeekMessageW(&msg, NULL, 0, 0, PM_REMOVE)) {
      TranslateMessage(&msg);
      DispatchMessageW(&msg);
    }
    p_ghostty_app_tick(app);
    if (render_count > after) return true;
  }
  return false;
}

// Count pixels in rows [y0, y1) that differ from the background (#102030).
static size_t ink(const ghostty_frame_s* f, uint32_t y0, uint32_t y1) {
  size_t n = 0;
  for (uint32_t y = y0; y < y1 && y < f->height; y++) {
    const uint8_t* row = (const uint8_t*)f->pixels + (size_t)y * f->stride;
    for (uint32_t x = 0; x < f->width; x++) {
      const uint8_t* p = row + x * 4;
      if (p[0] != 0x30 || p[1] != 0x20 || p[2] != 0x10) n++;
    }
  }
  return n;
}

// Wait for a 640x400 frame whose top 100 rows have more than min_ink
// non-background pixels. On success *out holds that frame (caller frees).
static bool wait_ink(ghostty_app_t app, ghostty_surface_t surface,
                     ghostty_frame_s* out, size_t min_ink, DWORD timeout_ms) {
  if (out->_internal) p_ghostty_frame_free(out);
  DWORD start = GetTickCount();
  while (GetTickCount() - start < timeout_ms) {
    wait_render(app, render_count, 500);
    ghostty_frame_s f;
    while (p_ghostty_surface_take_frame(surface, &f)) {
      if (f.width == 640 && f.height == 400 && ink(&f, 0, 100) > min_ink) {
        if (out->_internal) p_ghostty_frame_free(out);
        *out = f;
      } else {
        p_ghostty_frame_free(&f);
      }
    }
    if (out->_internal) return true;
  }
  return false;
}

// Write a frame as a 32-bit top-down BMP so it can be inspected.
static void write_bmp(const char* path, const ghostty_frame_s* f) {
  FILE* fp = fopen(path, "wb");
  if (!fp) return;
  uint32_t size = f->stride * f->height;
  uint8_t h[54] = {'B', 'M'};
  *(uint32_t*)(h + 2) = 54 + size;
  *(uint32_t*)(h + 10) = 54;
  *(uint32_t*)(h + 14) = 40;
  *(int32_t*)(h + 18) = (int32_t)f->width;
  *(int32_t*)(h + 22) = -(int32_t)f->height;  // negative = top-down
  *(uint16_t*)(h + 26) = 1;
  *(uint16_t*)(h + 28) = 32;
  *(uint32_t*)(h + 34) = size;
  fwrite(h, 1, sizeof h, fp);
  fwrite(f->pixels, 1, size, fp);
  fclose(fp);
}

int main(int argc, char** argv) {
  const char* dll = argc > 1 ? argv[1] : "ghostty-internal.dll";
  HMODULE mod = LoadLibraryA(dll);
  CHECK(mod != NULL, "LoadLibrary(%s) failed: %lu", dll, GetLastError());

#define LOAD(name)                                              \
  p_##name = (__typeof__(&name))(void*)GetProcAddress(mod, #name); \
  CHECK(p_##name != NULL, "missing export %s", #name);
  FNS(LOAD)

  // 1. Init with CLI args. The background color lets us check pixels.
  char* gargv[] = {"smoke.exe", "--background=#102030",
                   "--window-padding-x=0", "--window-padding-y=0",
                   "--command=cmd.exe /k echo smoke", NULL};
  CHECK(p_ghostty_init(5, gargv) == GHOSTTY_SUCCESS, "ghostty_init failed");

  // 2. Config
  ghostty_config_t config = p_ghostty_config_new();
  CHECK(config != NULL, "config_new failed");
  p_ghostty_config_load_cli_args(config);
  p_ghostty_config_finalize(config);
  CHECK(p_ghostty_config_diagnostics_count(config) == 0,
        "config has %u diagnostics",
        p_ghostty_config_diagnostics_count(config));

  // 3. App
  wake_event = CreateEventW(NULL, FALSE, FALSE, NULL);
  ghostty_runtime_config_s rt = {0};
  rt.wakeup_cb = wakeup_cb;
  rt.action_cb = action_cb;
  rt.read_clipboard_cb = read_clipboard_cb;
  rt.confirm_read_clipboard_cb = confirm_read_clipboard_cb;
  rt.write_clipboard_cb = write_clipboard_cb;
  ghostty_app_t app = p_ghostty_app_new(&rt, config);
  CHECK(app != NULL, "app_new failed");

  // 4. Surface with the Windows platform
  ghostty_surface_config_s sc = p_ghostty_surface_config_new();
  sc.platform_tag = GHOSTTY_PLATFORM_WINDOWS;
  sc.scale_factor = 1.0;
  ghostty_surface_t surface = p_ghostty_surface_new(app, &sc);
  CHECK(surface != NULL, "surface_new failed");

  // 5. Size, scale, focus
  p_ghostty_surface_set_content_scale(surface, 1.0, 1.0);
  p_ghostty_surface_set_size(surface, 640, 400);
  p_ghostty_surface_set_focus(surface, true);

  // 6. Wait until the shell's output ("smoke" and a prompt) is visible.
  ghostty_frame_s frame = {0};
  CHECK(wait_ink(app, surface, &frame, 0, 15000),
        "never got a 640x400 frame with text");

  // 7. Format and orientation. The bottom-right pixel is padding/background
  // so it must be the configured background colour, in BGRA order. Text is
  // at the top of the terminal, so a top-down frame has ink at the top and
  // none at the bottom.
  CHECK(frame.type == GHOSTTY_FRAME_MEMORY, "type=%d", frame.type);
  CHECK(frame.format == GHOSTTY_FRAME_FORMAT_BGRA8, "format=%d", frame.format);
  CHECK(frame.top_down, "frame not top-down");
  CHECK(frame.stride == 640 * 4, "stride=%u", frame.stride);
  const uint8_t* px = frame.pixels;
  const uint8_t* br = px + (size_t)(frame.height - 1) * frame.stride +
                      (size_t)(frame.width - 1) * 4;
  printf("bottom-right BGRA = %02x %02x %02x %02x\n", br[0], br[1], br[2], br[3]);
  CHECK(br[0] == 0x30 && br[1] == 0x20 && br[2] == 0x10,
        "unexpected background colour");
  size_t top = ink(&frame, 0, 100), bottom = ink(&frame, 300, 400);
  printf("ink: top=%zu bottom=%zu\n", top, bottom);
  CHECK(top > 50 && bottom == 0, "text not at the top (flipped frame?)");
  if (argc > 2) write_bmp(argv[2], &frame);

  // Typing reaches the shell and its output is rendered.
  p_ghostty_surface_text(surface, "echo zzzzzzzzzzzzzzzzzzzz\r", 26);
  CHECK(wait_ink(app, surface, &frame, top + 200, 10000),
        "typed command output never appeared");
  printf("ink after typing: top=%zu\n", ink(&frame, 0, 100));
  if (argc > 3) write_bmp(argv[3], &frame);
  p_ghostty_frame_free(&frame);

  // ghostty_surface_draw must not crash off the render thread.
  for (int i = 0; i < 20; i++) {
    p_ghostty_surface_set_size(surface, 600 + i * 4, 400);
    p_ghostty_surface_draw(surface);
  }
  CHECK(wait_render(app, render_count, 5000), "no RENDER after draw");
  while (p_ghostty_surface_take_frame(surface, &frame)) p_ghostty_frame_free(&frame);

  // 8. Free everything.
  p_ghostty_surface_free(surface);
  p_ghostty_app_free(app);
  p_ghostty_config_free(config);
  printf("PASS\n");
  return 0;
}
