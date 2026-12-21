using System.Runtime.InteropServices;
using DroidDesk.Windows.Contracts;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DXGI;
using Windows.Graphics.Capture;
using Windows.Graphics.DirectX;
using Windows.Graphics.DirectX.Direct3D11;
using WinRT;

namespace DroidDesk.Windows.ScreenCapture;

/// <summary>
/// Native WinRT Windows Graphics Capture + Direct3D11 implementation.
/// Captures desktop frames via <see cref="GraphicsCaptureItem"/> and <see cref="Direct3D11CaptureFramePool"/>
/// with RowPitch-aware staging texture copy into BGRA32.
/// </summary>
public sealed class WindowsGraphicsCaptureService : IScreenCaptureProvider, IDisposable
{
    private bool _isCapturing;
    private int _width = 1280;
    private int _height = 720;
    private ID3D11Device? _d3dDevice;
    private ID3D11DeviceContext? _d3dContext;
    private IDirect3DDevice? _winrtDevice;
    private GraphicsCaptureItem? _captureItem;
    private Direct3D11CaptureFramePool? _framePool;
    private GraphicsCaptureSession? _session;
    private ID3D11Texture2D? _stagingTexture;
    private byte[]? _frameBuffer;
    private bool _useGdiFallback;
    private int _screenWidth;
    private int _screenHeight;

    public bool IsSupported => GraphicsCaptureSession.IsSupported();
    public bool IsCapturing => _isCapturing;
    public (int Width, int Height) CurrentResolution => (_width, _height);

    public Task StartCaptureAsync(int monitorIndex, int width, int height, CancellationToken cancellationToken = default)
    {
        if (monitorIndex < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(monitorIndex), "Monitor index must be non-negative.");
        }

        _width = width;
        _height = height;
        _frameBuffer = new byte[width * height * 4];

        if (GraphicsCaptureSession.IsSupported())
        {
            try
            {
                InitializeWgc(width, height);
            }
            catch (Exception ex) when (ex is ArgumentException or COMException)
            {
                Console.WriteLine($"[WGC] InitializeWgc failed ({ex.GetType().Name}: {ex.Message}); enabling real-desktop GDI BitBlt capture fallback.");
                DisposeWgcResources();
                _useGdiFallback = true;
                _screenWidth = GetSystemMetrics(SM_CXSCREEN);
                _screenHeight = GetSystemMetrics(SM_CYSCREEN);
            }
        }
        else
        {
            _useGdiFallback = true;
            _screenWidth = GetSystemMetrics(SM_CXSCREEN);
            _screenHeight = GetSystemMetrics(SM_CYSCREEN);
        }

        _isCapturing = true;
        return Task.CompletedTask;
    }

    private void InitializeWgc(int width, int height)
    {
        D3D11.D3D11CreateDevice(
            null,
            DriverType.Hardware,
            DeviceCreationFlags.BgraSupport,
            [FeatureLevel.Level_11_0],
            out _d3dDevice,
            out _d3dContext).CheckError();

        using var dxgiDevice = _d3dDevice!.QueryInterface<IDXGIDevice>();
        CreateDirect3D11DeviceFromDXGIDevice(dxgiDevice.NativePointer, out var inspectablePtr).CheckError();
        _winrtDevice = MarshalInterface<IDirect3DDevice>.FromAbi(inspectablePtr);
        Marshal.Release(inspectablePtr);

        var hMonitor = MonitorFromPoint(new POINT { X = 0, Y = 0 }, MONITOR_DEFAULTTOPRIMARY);
        var interop = GraphicsCaptureItem.As<IGraphicsCaptureItemInterop>();
        var itemGuid = typeof(GraphicsCaptureItem).GUID;
        interop.CreateForMonitor(hMonitor, ref itemGuid, out var itemPtr);
        _captureItem = MarshalInterface<GraphicsCaptureItem>.FromAbi(itemPtr);
        Marshal.Release(itemPtr);

        _framePool = Direct3D11CaptureFramePool.CreateFreeThreaded(
            _winrtDevice,
            DirectXPixelFormat.B8G8R8A8UIntNormalized,
            2,
            _captureItem.Size);

        _session = _framePool.CreateCaptureSession(_captureItem);
        _session.StartCapture();

        _stagingTexture = _d3dDevice.CreateTexture2D(new Texture2DDescription
        {
            Width = (uint)_captureItem.Size.Width,
            Height = (uint)_captureItem.Size.Height,
            MipLevels = 1,
            ArraySize = 1,
            Format = Format.B8G8R8A8_UNorm,
            SampleDescription = new SampleDescription(1, 0),
            Usage = ResourceUsage.Staging,
            BindFlags = BindFlags.None,
            CPUAccessFlags = CpuAccessFlags.Read
        });
    }

    public byte[]? CaptureFrameBgra32()
    {
        if (!_isCapturing || _frameBuffer is null)
        {
            return null;
        }

        if (_useGdiFallback)
        {
            return CaptureFrameGdiBgra32();
        }

        if (_framePool is null || _d3dContext is null || _stagingTexture is null)
        {
            return null;
        }

        using var frame = _framePool.TryGetNextFrame();
        if (frame is null)
        {
            return null;
        }

        var access = frame.Surface.As<IDirect3DDxgiInterfaceAccess>();
        var texGuid = typeof(ID3D11Texture2D).GUID;
        access.GetInterface(ref texGuid, out var texPtr);
        using var sourceTex = new ID3D11Texture2D(texPtr);

        _d3dContext.CopyResource(_stagingTexture, sourceTex);
        var mapped = _d3dContext.Map(_stagingTexture, 0, MapMode.Read, Vortice.Direct3D11.MapFlags.None);
        try
        {
            int copyWidth = Math.Min(_width, frame.ContentSize.Width);
            int copyHeight = Math.Min(_height, frame.ContentSize.Height);
            int rowBytes = copyWidth * 4;
            for (int y = 0; y < copyHeight; y++)
            {
                IntPtr srcRow = IntPtr.Add(mapped.DataPointer, y * (int)mapped.RowPitch);
                Marshal.Copy(srcRow, _frameBuffer, y * (_width * 4), rowBytes);
            }
        }
        finally
        {
            _d3dContext.Unmap(_stagingTexture, 0);
        }

        return _frameBuffer;
    }

    public void OnDisplayResolutionChanged(int newWidth, int newHeight)
    {
        if (newWidth <= 0 || newHeight <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(newWidth), "Resolution must be positive.");
        }

        _width = newWidth;
        _height = newHeight;
        _frameBuffer = new byte[newWidth * newHeight * 4];
    }

    public Task StopCaptureAsync()
    {
        DisposeWgcResources();
        _isCapturing = false;
        return Task.CompletedTask;
    }

    public void Dispose()
    {
        DisposeWgcResources();
        _isCapturing = false;
    }

    private void DisposeWgcResources()
    {
        _session?.Dispose();
        _framePool?.Dispose();
        _stagingTexture?.Dispose();
        _d3dContext?.Dispose();
        _d3dDevice?.Dispose();
        _session = null;
        _framePool = null;
        _stagingTexture = null;
        _d3dContext = null;
        _d3dDevice = null;
        _captureItem = null;
        _winrtDevice = null;
    }

    private byte[]? CaptureFrameGdiBgra32()
    {
        if (_frameBuffer is null || _screenWidth <= 0 || _screenHeight <= 0)
        {
            return null;
        }

        IntPtr screenDc = GetDC(IntPtr.Zero);
        if (screenDc == IntPtr.Zero)
        {
            return null;
        }

        IntPtr memDc = CreateCompatibleDC(screenDc);
        if (memDc == IntPtr.Zero)
        {
            ReleaseDC(IntPtr.Zero, screenDc);
            return null;
        }

        IntPtr hBitmap = CreateCompatibleBitmap(screenDc, _width, _height);
        if (hBitmap == IntPtr.Zero)
        {
            DeleteDC(memDc);
            ReleaseDC(IntPtr.Zero, screenDc);
            return null;
        }

        IntPtr oldObj = SelectObject(memDc, hBitmap);
        try
        {
            SetStretchBltMode(memDc, HALFTONE);
            StretchBlt(memDc, 0, 0, _width, _height, screenDc, 0, 0, _screenWidth, _screenHeight, SRCCOPY);

            var bmi = new BITMAPINFO
            {
                bmiHeader = new BITMAPINFOHEADER
                {
                    biSize = (uint)Marshal.SizeOf<BITMAPINFOHEADER>(),
                    biWidth = _width,
                    biHeight = -_height, // top-down DIB
                    biPlanes = 1,
                    biBitCount = 32,
                    biCompression = BI_RGB
                }
            };

            int scanlines = GetDIBits(memDc, hBitmap, 0, (uint)_height, _frameBuffer, ref bmi, DIB_RGB_COLORS);
            return scanlines > 0 ? _frameBuffer : null;
        }
        finally
        {
            SelectObject(memDc, oldObj);
            DeleteObject(hBitmap);
            DeleteDC(memDc);
            ReleaseDC(IntPtr.Zero, screenDc);
        }
    }

    private const int SM_CXSCREEN = 0;
    private const int SM_CYSCREEN = 1;
    private const int HALFTONE = 4;
    private const uint SRCCOPY = 0x00CC0020;
    private const uint BI_RGB = 0;
    private const uint DIB_RGB_COLORS = 0;

    [StructLayout(LayoutKind.Sequential)]
    private struct BITMAPINFOHEADER
    {
        public uint biSize;
        public int biWidth;
        public int biHeight;
        public ushort biPlanes;
        public ushort biBitCount;
        public uint biCompression;
        public uint biSizeImage;
        public int biXPelsPerMeter;
        public int biYPelsPerMeter;
        public uint biClrUsed;
        public uint biClrImportant;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BITMAPINFO
    {
        public BITMAPINFOHEADER bmiHeader;
        public uint bmiColors;
    }

    [DllImport("user32.dll")] private static extern int GetSystemMetrics(int nIndex);
    [DllImport("user32.dll")] private static extern IntPtr GetDC(IntPtr hWnd);
    [DllImport("user32.dll")] private static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);
    [DllImport("gdi32.dll")] private static extern IntPtr CreateCompatibleDC(IntPtr hdc);
    [DllImport("gdi32.dll")] private static extern bool DeleteDC(IntPtr hdc);
    [DllImport("gdi32.dll")] private static extern IntPtr CreateCompatibleBitmap(IntPtr hdc, int nWidth, int nHeight);
    [DllImport("gdi32.dll")] private static extern IntPtr SelectObject(IntPtr hdc, IntPtr hgdiobj);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr hObject);
    [DllImport("gdi32.dll")] private static extern int SetStretchBltMode(IntPtr hdc, int mode);
    [DllImport("gdi32.dll")] private static extern bool StretchBlt(IntPtr hdcDest, int xDest, int yDest, int wDest, int hDest, IntPtr hdcSrc, int xSrc, int ySrc, int wSrc, int hSrc, uint rop);
    [DllImport("gdi32.dll")] private static extern int GetDIBits(IntPtr hdc, IntPtr hbmp, uint uStartScan, uint cScanLines, [Out] byte[] lpvBits, ref BITMAPINFO lpbi, uint uUsage);

    private const uint MONITOR_DEFAULTTOPRIMARY = 1;

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT { public int X; public int Y; }

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromPoint(POINT pt, uint dwFlags);

    [DllImport("d3d11.dll", PreserveSig = true)]
    private static extern SharpGen.Runtime.Result CreateDirect3D11DeviceFromDXGIDevice(IntPtr dxgiDevice, out IntPtr graphicsDevice);

    [ComImport, Guid("3628E81B-3CAC-4C60-B7F4-23CE0E0C3356"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IGraphicsCaptureItemInterop
    {
        void CreateForMonitor(IntPtr monitor, ref Guid iid, out IntPtr result);
    }

    [ComImport, Guid("A9B3D012-3DF2-4EE3-B8D1-8695F457D3C1"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IDirect3DDxgiInterfaceAccess
    {
        void GetInterface(ref Guid iid, out IntPtr p);
    }
}
