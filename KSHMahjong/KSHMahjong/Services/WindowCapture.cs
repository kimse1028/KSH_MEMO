using System.Diagnostics;
using System.Runtime.InteropServices;
using KshMahjong.Core.Screen;

namespace KshMahjong.Services;

// 창 하나를 Windows 의 화면 캡처 기능(Windows.Graphics.Capture)으로 찍음 (v3.8.1)
//  - PrintWindow 가 까맣게만 줄 때 씀 (동영상을 그래픽 카드가 바로 그리는 창). 모니터가 아니라 그 창만 찍으니 다른 창에 가려져 있어도 됨
//  - Windows 10 1903 부터. 안 되는 PC 면 Open 이 null 이고 앱은 다른 방법으로 이어 감
//  - 이 기능은 .NET 에 따로 큰 묶음(25MB)을 넣어야 쓸 수 있어서, 쓰는 몇 개만 직접 부름.
//    숫자는 함수표의 몇 번째 칸인지 (Windows SDK 메타데이터에서 확인한 순서)
internal sealed unsafe class WindowCapture : IDisposable
{
    public nint Window { get; }
    private nint _device, _context, _winDevice, _item, _pool, _session, _staging;
    private Size _size, _stagingSize;
    private Frame? _last;                       // 바뀐 게 없으면 새 그림이 안 옴 -> 마지막 것을 그대로 씀

    private WindowCapture(nint window) => Window = window;

    public static WindowCapture? Open(nint window)
    {
        if (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 18362)) return null;
        var capture = new WindowCapture(window);
        try
        {
            capture.Start();
            return capture;
        }
        catch (Exception e) when (e is COMException or DllNotFoundException or EntryPointNotFoundException or InvalidCastException or NotSupportedException or UnauthorizedAccessException or ArgumentException)
        {
            capture.Dispose();
            return null;
        }
    }

    private void Start()
    {
        if (!_com) { CoIncrementMTAUsage(out _); _com = true; }     // 뒤에서 도는 스레드에서 부르기 때문
        // 그래픽 카드로 안 되면 소프트웨어(WARP)로
        if (D3D11CreateDevice(0, Hardware, 0, BgraSupport, 0, 0, SdkVersion, out _device, 0, out _context) < 0)
            Check(D3D11CreateDevice(0, Warp, 0, BgraSupport, 0, 0, SdkVersion, out _device, 0, out _context));
        nint dxgi = As(_device, IDXGIDevice), inspectable = 0;
        try
        {
            Check(CreateDirect3D11DeviceFromDXGIDevice(dxgi, out inspectable));
            _winDevice = As(inspectable, IDirect3DDevice);
        }
        finally { Free(ref dxgi); Free(ref inspectable); }

        nint interop = Factory("Windows.Graphics.Capture.GraphicsCaptureItem", IGraphicsCaptureItemInterop);
        try
        {
            nint item;
            fixed (Guid* id = &IGraphicsCaptureItem) Check(((delegate* unmanaged<nint, nint, Guid*, nint*, int>)Slot(interop, 3))(interop, Window, id, &item));
            _item = item;
        }
        finally { Free(ref interop); }
        Size size;
        Check(((delegate* unmanaged<nint, Size*, int>)Slot(_item, 7))(_item, &size));
        _size = size;

        nint pools = Factory("Windows.Graphics.Capture.Direct3D11CaptureFramePool", IFramePoolStatics2);
        try
        {
            nint pool;
            Check(((delegate* unmanaged<nint, nint, int, int, Size, nint*, int>)Slot(pools, 6))(pools, _winDevice, Bgra8, 2, _size, &pool));
            _pool = pool;
        }
        finally { Free(ref pools); }
        nint session;
        Check(((delegate* unmanaged<nint, nint, nint*, int>)Slot(_pool, 10))(_pool, _item, &session));
        _session = session;
        Turn(IGraphicsCaptureSession2, false);              // 마우스 화살표는 안 찍음
        Turn(IGraphicsCaptureSession3, false);              // 찍는 창에 노란 테두리 안 그림 (Windows 11. 10 은 늘 그려짐)
        Check(((delegate* unmanaged<nint, int>)Slot(_session, 6))(_session));
    }

    // 지금 모습. 처음 한 장은 잠깐 기다림
    public Frame? Take()
    {
        var clock = Stopwatch.StartNew();
        do
        {
            nint newest = 0;
            while (true)
            {
                nint next;
                if (((delegate* unmanaged<nint, nint*, int>)Slot(_pool, 7))(_pool, &next) < 0 || next == 0) break;
                Close(ref newest);
                newest = next;
            }
            if (newest != 0)
            {
                try { if (Read(newest) is { } frame) _last = frame; }
                finally { Close(ref newest); }
            }
            if (_last == null) Thread.Sleep(15);
        } while (_last == null && clock.ElapsedMilliseconds < 700);
        return _last;
    }

    private Frame? Read(nint frame)
    {
        Size size;
        Check(((delegate* unmanaged<nint, Size*, int>)Slot(frame, 8))(frame, &size));
        if (size.Width <= 0 || size.Height <= 0) return null;
        if (size.Width != _size.Width || size.Height != _size.Height)
        {
            // 창 크기가 바뀜 -> 그 크기로 다시 받음 (이번 장은 잘려 있을 수 있어서 버림)
            _size = size;
            Check(((delegate* unmanaged<nint, nint, int, int, Size, int>)Slot(_pool, 6))(_pool, _winDevice, Bgra8, 2, _size));
            _last = null;
            return null;
        }
        nint surface = 0, access = 0, texture = 0;
        try
        {
            Check(((delegate* unmanaged<nint, nint*, int>)Slot(frame, 6))(frame, &surface));
            access = As(surface, IDirect3DDxgiInterfaceAccess);
            fixed (Guid* id = &ID3D11Texture2D) Check(((delegate* unmanaged<nint, Guid*, nint*, int>)Slot(access, 3))(access, id, &texture));
            // 그래픽 카드에 있는 그림을 읽을 수 있는 곳으로 복사
            if (_staging == 0 || _stagingSize.Width != size.Width || _stagingSize.Height != size.Height)
            {
                Free(ref _staging);
                TextureDesc desc;
                ((delegate* unmanaged<nint, TextureDesc*, void>)Slot(texture, 10))(texture, &desc);
                (desc.Usage, desc.BindFlags, desc.CpuAccess, desc.Misc) = (Staging, 0, CpuRead, 0);
                nint made;
                Check(((delegate* unmanaged<nint, TextureDesc*, nint, nint*, int>)Slot(_device, 5))(_device, &desc, 0, &made));
                _staging = made;
                _stagingSize = new((int)desc.Width, (int)desc.Height);
            }
            ((delegate* unmanaged<nint, nint, nint, void>)Slot(_context, 47))(_context, _staging, texture);
            Mapped map;
            Check(((delegate* unmanaged<nint, nint, uint, uint, uint, Mapped*, int>)Slot(_context, 14))(_context, _staging, 0, MapRead, 0, &map));
            try
            {
                int w = Math.Min(size.Width, _stagingSize.Width), h = Math.Min(size.Height, _stagingSize.Height);
                var data = new byte[w * h * 4];
                for (int y = 0; y < h; y++) Marshal.Copy(map.Data + y * (nint)map.RowPitch, data, y * w * 4, w * 4);
                return new Frame(w, h, data);
            }
            finally { ((delegate* unmanaged<nint, nint, uint, void>)Slot(_context, 15))(_context, _staging, 0); }
        }
        finally { Free(ref texture); Free(ref access); Free(ref surface); }
    }

    public void Dispose()
    {
        Close(ref _session);
        Close(ref _pool);
        Free(ref _item);
        Free(ref _staging);
        Free(ref _winDevice);
        Free(ref _context);
        Free(ref _device);
        _last = null;
    }

    // ================= 부르는 도구 =================
    private static bool _com;

    private static nint Slot(nint o, int i) => (*(nint**)o)[i];

    private static void Check(int result) { if (result < 0) Marshal.ThrowExceptionForHR(result); }

    private static nint As(nint o, in Guid id)
    {
        Check(Marshal.QueryInterface(o, in id, out nint found));
        return found;
    }

    private static void Free(ref nint o)
    {
        if (o != 0) Marshal.Release(o);
        o = 0;
    }

    // 다 쓴 것을 바로 닫음 (IClosable)
    private static void Close(ref nint o)
    {
        if (o != 0 && Marshal.QueryInterface(o, in IClosable, out nint closable) >= 0)
        {
            ((delegate* unmanaged<nint, int>)Slot(closable, 6))(closable);
            Marshal.Release(closable);
        }
        Free(ref o);
    }

    private static nint Factory(string name, in Guid id)
    {
        Check(WindowsCreateString(name, name.Length, out nint text));
        try
        {
            Check(RoGetActivationFactory(text, in id, out nint factory));
            return factory;
        }
        finally { WindowsDeleteString(text); }
    }

    // 켜고 끄는 값. 없는 Windows 면 그냥 넘어감
    private void Turn(in Guid id, bool on)
    {
        if (Marshal.QueryInterface(_session, in id, out nint option) < 0) return;
        ((delegate* unmanaged<nint, byte, int>)Slot(option, 7))(option, on ? (byte)1 : (byte)0);
        Marshal.Release(option);
    }

    private const int Hardware = 1, Warp = 5, Bgra8 = 87;
    private const uint BgraSupport = 0x20, SdkVersion = 7, Staging = 3, CpuRead = 0x20000, MapRead = 1;

    [StructLayout(LayoutKind.Sequential)] private readonly record struct Size(int Width, int Height);
    [StructLayout(LayoutKind.Sequential)] private struct TextureDesc { public uint Width, Height, Mips, Array, Format, SampleCount, SampleQuality, Usage, BindFlags, CpuAccess, Misc; }
    [StructLayout(LayoutKind.Sequential)] private struct Mapped { public nint Data; public uint RowPitch, DepthPitch; }

    private static readonly Guid
        IDXGIDevice = new("54ec77fa-1377-44e6-8c32-88fd5f44c84c"),
        ID3D11Texture2D = new("6f15aaf2-d208-4e89-9ab4-489535d34f9c"),
        IDirect3DDevice = new("a37624ab-8d5f-4650-9d3e-9eae3d9bc670"),
        IDirect3DDxgiInterfaceAccess = new("a9b3d012-3df2-4ee3-b8d1-8695f457d3c1"),
        IGraphicsCaptureItemInterop = new("3628e81b-3cac-4c60-b7f4-23ce0e0c3356"),
        IGraphicsCaptureItem = new("79c3f95b-31f7-4ec2-a464-632ef5d30760"),
        IFramePoolStatics2 = new("589b103f-6bbc-5df5-a991-02e28b3b66d5"),
        IGraphicsCaptureSession2 = new("2c39ae40-7d2e-5044-804e-8b6799d4cf9e"),
        IGraphicsCaptureSession3 = new("f2cdd966-22ae-5ea1-9596-3a289344c3be"),
        IClosable = new("30d5a829-7fa4-4026-83bb-d75bae4ea99e");

    [DllImport("d3d11.dll")] private static extern int D3D11CreateDevice(nint adapter, int driver, nint software, uint flags, nint levels, uint levelCount, uint sdk, out nint device, nint level, out nint context);
    [DllImport("d3d11.dll")] private static extern int CreateDirect3D11DeviceFromDXGIDevice(nint dxgi, out nint device);
    [DllImport("ole32.dll")] private static extern int CoIncrementMTAUsage(out nint cookie);
    [DllImport("combase.dll")] private static extern int RoGetActivationFactory(nint name, in Guid id, out nint factory);
    [DllImport("combase.dll", CharSet = CharSet.Unicode)] private static extern int WindowsCreateString(string text, int length, out nint made);
    [DllImport("combase.dll")] private static extern int WindowsDeleteString(nint text);
}
