# Local patches to libxev

Upstream: https://github.com/mitchellh/libxev at 819ffa180ca20e31c7eded74e2e1aceb1eab557f
(the tarball Ghostty pins). License: MIT, see LICENSE.

## src/watcher/async.zig: AsyncIOCP shares its state between copies

On Windows (IOCP backend) `xev.Async` kept its waiter and wakeup flag
inline. Ghostty copies `xev.Async` values (for example the renderer's
wakeup is stored by value in `termio.Options`, `Termio` and the stream
handler), so `notify()` on a copy never saw the waiter that `wait()`
registered on the original. The copy only set its own flag, and the
render thread was woken by its cursor-blink timer instead: about one
frame every 600 ms during output.

The state now lives in a heap allocation that copies share, as the
fd-based backends share an fd. Only the owner calls `deinit`.
