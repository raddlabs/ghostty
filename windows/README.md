# Ghostty for Windows (unofficial port)

This directory holds the native Windows app: a WinUI 3 (.NET 10,
unpackaged) host around `ghostty-internal.dll`, which is libghostty built
through the embedded C API. This is an unofficial port and is not
supported by the Ghostty project.

## Building

```sh
# libghostty (from the repo root)
zig build -Dapp-runtime=none -Doptimize=ReleaseFast
# the app
cd windows/Ghostty
dotnet build -c Release -p:Platform=x64
```

## Configuration

Windows-only options and how the macOS options map are in
[CONFIG.md](CONFIG.md).

## Keyboard

The default keys follow upstream's Linux set plus Windows conventions
(Ctrl+C copies a selection, Ctrl+V pastes). See
[KEYBINDINGS.md](KEYBINDINGS.md).

## Graphics requirements

Ghostty renders with **OpenGL 4.3 core**. Each pane makes its own context
in an offscreen window. The app then copies finished frames into a
Direct3D 11 swap chain shown by XAML.

If no 4.3 context can be created, the pane shows "Ghostty needs OpenGL
4.3" with the driver's reason and the adapter it found. Instead of a
blank window, you get something like:

> OpenGL 4.3 is required, but the driver refused it (error 0xc0072095).
> Adapter: GDI Generic (Microsoft Corporation), OpenGL 1.1.0

The same text goes to `%LOCALAPPDATA%\ghostty\logs\ghostty.log`. Hosts
that embed libghostty can read it with `ghostty_last_error()` after
`ghostty_app_new` or `ghostty_surface_new` returns NULL.

### Behaviour matrix

| Environment | Expected | Verified |
| --- | --- | --- |
| GPU with a current vendor driver that offers GL 4.3+ | Works | NVIDIA RTX 3050, driver 610.88 (GL 4.6) |
| Driver refuses a 4.3 core context | Pane explains the failure; app stays usable | Yes, simulated with `GHOSTTY_DEBUG_GL_VERSION=9.9` |
| No GPU driver ("Microsoft Basic Display Adapter", "GDI Generic" GL 1.1) | Pane explains the failure (expected) | Not yet (#77) |
| Remote Desktop | Depends on whether the session uses a hardware adapter (expected) | Not yet (#77) |
| Hyper-V VM without GPU partitioning | Pane explains the failure (expected) | Not yet (#77) |
| Older integrated GPUs whose Windows driver stops below GL 4.3 | Pane explains the failure (expected) | Not yet (#77) |

### Software rendering fallback (unsupported)

Windows does not list `opengl32.dll` among KnownDLLs, and
`ghostty-internal.dll` imports it by name. So an `opengl32.dll` placed
next to `Ghostty.exe` should load in place of the system one. We checked
those preconditions, but have not yet loaded an app-local copy (#77). Mesa's
llvmpipe driver (for example from the mesa-dist-win project) provides GL
4.5 core on the CPU, so it should let Ghostty run without a GPU driver,
but slowly. We have not tested Mesa itself, and we do not ship
it.

### Testing the failure path

Debug builds of libghostty honour `GHOSTTY_DEBUG_GL_VERSION=M.m`, which
requests that version instead of 4.3. For example, `9.9` makes every
driver refuse the context.
