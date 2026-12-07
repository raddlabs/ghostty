using System.Numerics;
using System.Runtime.InteropServices;
using Ghostty.Native;
using SwapChainPanel = Microsoft.UI.Xaml.Controls.SwapChainPanel;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DXGI;
using WinRT;

namespace Ghostty.Rendering;

/// <summary>
/// Presents libghostty CPU frames (top-down premultiplied BGRA8, sRGB
/// encoded) on a SwapChainPanel through a DXGI composition swapchain.
///
/// The swapchain is always the size of the latest frame and is shown 1:1
/// in physical pixels: we apply the inverse of the panel's composition
/// scale so XAML doesn't scale it. Frames can lag the panel size during a
/// resize; the uncovered area shows the panel background.
/// </summary>
internal sealed class FramePresenter : IDisposable
{
    static ID3D11Device? _device;
    static ID3D11DeviceContext? _context;
    static IDXGIFactory2? _factory;

    readonly SwapChainPanel _panel;
    IDXGISwapChain1? _swapChain;
    uint _width, _height;
    float _scaleX = 1, _scaleY = 1;

    public FramePresenter(SwapChainPanel panel)
    {
        _panel = panel;
    }

    static void EnsureDevice()
    {
        if (_device is not null) return;

        FeatureLevel[] levels = [FeatureLevel.Level_11_1, FeatureLevel.Level_11_0, FeatureLevel.Level_10_1, FeatureLevel.Level_10_0];
        var flags = DeviceCreationFlags.BgraSupport;
        if (D3D11.D3D11CreateDevice((IDXGIAdapter?)null, DriverType.Hardware, flags, levels, out ID3D11Device device, out ID3D11DeviceContext context).Failure)
        {
            // No usable GPU (e.g. some VMs): fall back to WARP.
            D3D11.D3D11CreateDevice((IDXGIAdapter?)null, DriverType.Warp, flags, levels, out device, out context).CheckError();
        }
        _device = device!;
        _context = context!;

        using var dxgiDevice = _device.QueryInterface<IDXGIDevice>();
        using var adapter = dxgiDevice.GetAdapter();
        _factory = adapter.GetParent<IDXGIFactory2>();
    }

    /// <summary>Update the composition scale the panel reports.</summary>
    public void SetCompositionScale(float x, float y)
    {
        _scaleX = x > 0 ? x : 1;
        _scaleY = y > 0 ? y : 1;
        ApplyTransform();
    }

    void ApplyTransform()
    {
        if (_swapChain is null) return;
        using var sc2 = _swapChain.QueryInterfaceOrNull<IDXGISwapChain2>();
        if (sc2 is not null)
            sc2.MatrixTransform = Matrix3x2.CreateScale(1f / _scaleX, 1f / _scaleY);
    }

    public unsafe void Present(in Frame frame)
    {
        if (frame.Type != FrameType.Memory || frame.Format != FrameFormat.Bgra8 || frame.Pixels == 0)
            return;
        if (frame.Width == 0 || frame.Height == 0) return;

        EnsureDevice();

        if (_swapChain is null)
        {
            var desc = new SwapChainDescription1
            {
                Width = frame.Width,
                Height = frame.Height,
                Format = Format.B8G8R8A8_UNorm,
                BufferCount = 2,
                BufferUsage = Usage.RenderTargetOutput,
                SampleDescription = new SampleDescription(1, 0),
                Scaling = Scaling.Stretch,
                SwapEffect = SwapEffect.FlipSequential,
                AlphaMode = AlphaMode.Premultiplied,
            };
            _swapChain = _factory!.CreateSwapChainForComposition(_device!, desc);
            _width = frame.Width;
            _height = frame.Height;
            SetPanelSwapChain(_panel, _swapChain.NativePointer);
            ApplyTransform();
        }
        else if (frame.Width != _width || frame.Height != _height)
        {
            _swapChain.ResizeBuffers(2, frame.Width, frame.Height, Format.B8G8R8A8_UNorm, SwapChainFlags.None).CheckError();
            _width = frame.Width;
            _height = frame.Height;
            ApplyTransform();
        }

        using (var back = _swapChain.GetBuffer<ID3D11Texture2D>(0))
        {
            _context!.UpdateSubresource(back, 0, null, frame.Pixels, frame.Stride, 0);
        }
        _swapChain.Present(0, PresentFlags.None);
    }

    /// <summary>ISwapChainPanelNative::SetSwapChain via a raw vtable call.</summary>
    static unsafe void SetPanelSwapChain(SwapChainPanel panel, nint swapChain)
    {
        var iid = new Guid("63aad0b8-7c24-40ff-85a8-640d944cc325");
        var unknown = MarshalInspectable<SwapChainPanel>.FromManaged(panel);
        try
        {
            Marshal.ThrowExceptionForHR(Marshal.QueryInterface(unknown, in iid, out var native));
            try
            {
                var vtbl = *(nint**)native;
                var setSwapChain = (delegate* unmanaged[Stdcall]<nint, nint, int>)vtbl[3];
                Marshal.ThrowExceptionForHR(setSwapChain(native, swapChain));
            }
            finally
            {
                Marshal.Release(native);
            }
        }
        finally
        {
            Marshal.Release(unknown);
        }
    }

    public void Dispose()
    {
        if (_swapChain is not null)
        {
            try { SetPanelSwapChain(_panel, 0); } catch { }
            _swapChain.Dispose();
            _swapChain = null;
        }
    }
}
