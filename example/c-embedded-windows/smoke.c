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

  // 6. Wait for a frame of the right size.
  ghostty_frame_s frame = {0};
  bool got = false;
  for (int i = 0; i < 50 && !got; i++) {
    CHECK(wait_render(app, render_count, 10000), "no RENDER action");
    while (p_ghostty_surface_take_frame(surface, &frame)) {
      if (frame.width == 640 && frame.height == 400) {
        got = true;
        break;
      }
      p_ghostty_frame_free(&frame);
    }
  }
  CHECK(got, "never got a 640x400 frame");

  // 7. Format and orientation. The bottom-right pixel is padding/background
  // so it must be the configured background colour, in BGRA order.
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
