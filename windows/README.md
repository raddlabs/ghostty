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
| Discrete or integrated GPU with a vendor driver (NVIDIA, AMD, Intel Gen 7+) | Works (GL 4.6) | NVIDIA RTX 3050, driver 610.88 |
| Driver refuses 4.3 core | Pane explains the failure; app stays usable | Yes, simulated (see below) |
| No GPU driver: "Microsoft Basic Display Adapter" or "GDI Generic" GL 1.1 | Pane explains the failure | Same code path as above; not run on real hardware |
| Remote Desktop, Windows 10/11 host with a GPU | Works when RDP uses the hardware adapter (the default on recent Windows; group policy "Use hardware graphics adapter for all Remote Desktop Services sessions") | Not yet |
| Hyper-V VM without GPU partitioning | No 4.3 driver; pane explains the failure | Not yet |
| Older Intel iGPU (Haswell and earlier, max GL 4.0 to 4.2 on Windows) | Pane explains the failure | Not yet |

### Software rendering fallback (unsupported)

Windows does not list `opengl32.dll` among KnownDLLs, and
`ghostty-internal.dll` imports it by name. So an `opengl32.dll` placed
next to `Ghostty.exe` is loaded in place of the system one. Mesa's
llvmpipe driver (for example from the mesa-dist-win project) provides GL
4.5 core on the CPU, so it should let Ghostty run without a GPU driver,
but slowly. We have checked the loading mechanism but not Mesa itself,
and we do not ship Mesa.

### Testing the failure path

Debug builds of libghostty honour `GHOSTTY_DEBUG_GL_VERSION=M.m`, which
requests that version instead of 4.3. For example, `9.9` makes every
driver refuse the context.
