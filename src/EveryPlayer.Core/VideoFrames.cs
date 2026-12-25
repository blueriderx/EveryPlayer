using System.Runtime.InteropServices;
using Windows.Graphics.DirectX.Direct3D11;
using Windows.Media.Playback;
using WinRT;

namespace EveryPlayer.Core;

/// <summary>Pictures of the video being played, for whoever wants to draw them.</summary>
public interface IVideoSource
{
    /// <summary>Zero by zero when what is playing has no pictures.</summary>
    (int Width, int Height) VideoSize { get; }

    /// <summary>A new picture is due. Arrives on any thread.</summary>
    event Action? FrameAvailable;

    /// <summary>Scales the current picture to the given size and writes it as 32-bit BGRA, without padding.</summary>
    bool CopyFrame(byte[] pixels, int width, int height);
}

/// <summary>
/// Copies the player's current picture from the graphics card. Three calls of Direct3D 11 are needed for that, made
/// here through their tables directly because .NET has no wrapper for them.
/// </summary>
internal sealed unsafe class VideoFrames : IDisposable
{
    private const int Bgra8 = 87; // DXGI_FORMAT_B8G8R8A8_UNORM

    private IntPtr _device;
    private IntPtr _context;
    private IntPtr _picture;   // the player draws here
    private IntPtr _readable;  // and we read here
    private IDirect3DSurface? _surface;
    private int _width;
    private int _height;

    public VideoFrames()
    {
        const int hardware = 1, warp = 5;
        const uint bgraSupport = 0x20;
        const uint sdkVersion = 7;
        if (D3D11CreateDevice(IntPtr.Zero, hardware, IntPtr.Zero, bgraSupport, IntPtr.Zero, 0, sdkVersion, out _device, out _, out _context) < 0)
        {
            Marshal.ThrowExceptionForHR(D3D11CreateDevice(
                IntPtr.Zero, warp, IntPtr.Zero, bgraSupport, IntPtr.Zero, 0, sdkVersion, out _device, out _, out _context));
        }
    }

    public void Copy(MediaPlayer player, byte[] pixels, int width, int height)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(pixels.Length, width * height * 4);
        if (width != _width || height != _height)
        {
            Resize(width, height);
        }

        player.CopyFrameToVideoSurface(_surface!);

        var context = *(void***)_context;
        ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, IntPtr, void>)context[47])(_context, _readable, _picture); // CopyResource
        const uint read = 1;
        Mapped mapped;
        Marshal.ThrowExceptionForHR(((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, uint, uint, uint, Mapped*, int>)context[14])(
            _context, _readable, 0, read, 0, &mapped)); // Map
        try
        {
            for (var y = 0; y < height; y++)
            {
                Marshal.Copy(mapped.Data + y * (int)mapped.RowPitch, pixels, y * width * 4, width * 4);
            }
        }
        finally
        {
            ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, uint, void>)context[15])(_context, _readable, 0); // Unmap
        }
    }

    public void Dispose()
    {
        ReleasePictures();
        Release(ref _context);
        Release(ref _device);
    }

    private void Resize(int width, int height)
    {
        ReleasePictures();
        const uint renderTarget = 0x20, cpuRead = 0x20000;
        _picture = CreateTexture(width, height, usage: 0, renderTarget, 0);
        _readable = CreateTexture(width, height, usage: 3, 0, cpuRead);

        var dxgiSurface = new Guid("cafcb56c-6ac3-4889-bf47-9e23bbd260ec");
        Marshal.ThrowExceptionForHR(Marshal.QueryInterface(_picture, in dxgiSurface, out var dxgi));
        try
        {
            Marshal.ThrowExceptionForHR(CreateDirect3D11SurfaceFromDXGISurface(dxgi, out var surface));
            _surface = MarshalInterface<IDirect3DSurface>.FromAbi(surface);
            Marshal.Release(surface);
        }
        finally
        {
            Marshal.Release(dxgi);
        }

        _width = width;
        _height = height;
    }

    private IntPtr CreateTexture(int width, int height, uint usage, uint bind, uint cpu)
    {
        var description = new TextureDescription
        {
            Width = (uint)width, Height = (uint)height, MipLevels = 1, ArraySize = 1, Format = Bgra8, SampleCount = 1,
            Usage = usage, BindFlags = bind, CpuAccessFlags = cpu,
        };
        IntPtr texture;
        Marshal.ThrowExceptionForHR(((delegate* unmanaged[Stdcall]<IntPtr, TextureDescription*, void*, IntPtr*, int>)(*(void***)_device)[5])(
            _device, &description, null, &texture)); // CreateTexture2D
        return texture;
    }

    private void ReleasePictures()
    {
        _surface?.Dispose();
        _surface = null;
        Release(ref _picture);
        Release(ref _readable);
        _width = _height = 0;
    }

    private static void Release(ref IntPtr pointer)
    {
        if (pointer != IntPtr.Zero)
        {
            Marshal.Release(pointer);
            pointer = IntPtr.Zero;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct TextureDescription
    {
        public uint Width, Height, MipLevels, ArraySize;
        public int Format;
        public uint SampleCount, SampleQuality, Usage, BindFlags, CpuAccessFlags, MiscFlags;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Mapped
    {
        public IntPtr Data;
        public uint RowPitch, DepthPitch;
    }

    [DllImport("d3d11.dll")]
    private static extern int D3D11CreateDevice(IntPtr adapter, int driver, IntPtr software, uint flags, IntPtr levels, uint levelCount,
        uint sdkVersion, out IntPtr device, out int level, out IntPtr context);

    [DllImport("d3d11.dll")]
    private static extern int CreateDirect3D11SurfaceFromDXGISurface(IntPtr dxgiSurface, out IntPtr surface);
}
