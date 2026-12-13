using Windows.Graphics;
using Windows.Graphics.Capture;
using Windows.Graphics.DirectX;
using Windows.Graphics.DirectX.Direct3D11;
using Windows.Graphics.Imaging;

namespace DeskGlide;

// One window's pictures, with Windows.Graphics.Capture (Windows 10 2004+): a D3D11 device, a free-threaded frame pool (its
// FrameArrived comes on a worker thread, no dispatcher needed) and a session on the window. Windows only delivers a frame
// when the window's content changed (the cursor isn't captured), so a still window costs nothing. FrameArrived keeps only the
// newest frame (the one before is dropped at once), so the pool always has a free buffer and the last change is never lost;
// Next copies the newest to the CPU when the sender is ready for it.
public sealed class Capture : IDisposable {
  IDirect3DDevice dev; GraphicsCaptureItem item; Direct3D11CaptureFramePool pool; GraphicsCaptureSession session;
  Direct3D11CaptureFrame latest; SizeInt32 size;
  readonly AutoResetEvent ev = new(false);
  public volatile bool Closed;   // the window is gone
  public int Dropped;            // frames replaced by a newer one before they were sent

  public static bool Supported { get { try { return GraphicsCaptureSession.IsSupported(); } catch { return false; } } }

  public static Capture Start(IntPtr hwnd) {
    var c = new Capture();
    try {
      c.dev = Device();
      c.item = ItemFor(hwnd);
      c.size = c.item.Size;
      c.pool = Direct3D11CaptureFramePool.CreateFreeThreaded(c.dev, DirectXPixelFormat.B8G8R8A8UIntNormalized, 2, c.size);
      c.pool.FrameArrived += c.Arrived;
      c.item.Closed += (s, e) => { c.Closed = true; c.ev.Set(); };
      c.session = c.pool.CreateCaptureSession(c.item);
      try { c.session.IsCursorCaptureEnabled = false; } catch { }   // the viewer draws its own pointer
      NoBorder(c.session);
      c.session.StartCapture();
      return c;
    } catch { c.Dispose(); throw; }
  }

  void Arrived(Direct3D11CaptureFramePool p, object o) {
    Direct3D11CaptureFrame f; try { f = p.TryGetNextFrame(); } catch { return; }
    if (f == null) return;
    var old = Interlocked.Exchange(ref latest, f);
    if (old != null) { old.Dispose(); Interlocked.Increment(ref Dropped); }
    ev.Set();
  }

  // The newest frame since the last call, on the CPU (BGRA), or null if nothing changed within ms. The pool's buffers are
  // the size it was made with: a window that grew is recreated at its new size (its next frame fits), one that shrank is
  // cut to the content (Pic.W/H) when encoded.
  public Pic Next(int ms) {
    ev.WaitOne(ms);
    var f = Interlocked.Exchange(ref latest, null);
    if (f == null) return null;
    using (f) {
      var cs = f.ContentSize;
      if (cs.Width != size.Width || cs.Height != size.Height) {
        size = cs; try { pool.Recreate(dev, DirectXPixelFormat.B8G8R8A8UIntNormalized, 2, cs); } catch { }
      }
      var b = SoftwareBitmap.CreateCopyFromSurfaceAsync(f.Surface, BitmapAlphaMode.Ignore).AsTask().GetAwaiter().GetResult();
      return new Pic { B = b, W = Math.Min(cs.Width, b.PixelWidth), H = Math.Min(cs.Height, b.PixelHeight) };
    }
  }

  public void Dispose() {
    try { session?.Dispose(); } catch { }
    try { if (pool != null) { pool.FrameArrived -= Arrived; pool.Dispose(); } } catch { }
    try { Interlocked.Exchange(ref latest, null)?.Dispose(); } catch { }
    try { dev?.Dispose(); } catch { }
    ev.Set();
  }

  // ---------- JPEG: Windows.Graphics.Imaging (WIC), scaled so the long side is at most maxSide ----------
  // ponytail: JPEG per frame is simple and survives any frame being dropped. H.264 (Media Foundation's hardware encoder,
  // IMFSinkWriter or MediaTranscoder on the same D3D surfaces) would cut bandwidth 5-10x for video and scrolling, but needs
  // key frames, a decoder on the viewer and its own flow control: the upgrade path once JPEG is the limit.
  public static byte[] Encode(SoftwareBitmap b, int cw, int ch, int maxSide, double quality, out int w, out int h) {
    double f = Math.Min(1.0, maxSide / (double)Math.Max(cw, ch));
    uint sw = (uint)Math.Max(1, Math.Round(b.PixelWidth * f)), sh = (uint)Math.Max(1, Math.Round(b.PixelHeight * f));
    w = (int)Math.Min(sw, Math.Max(1, Math.Round(cw * f))); h = (int)Math.Min(sh, Math.Max(1, Math.Round(ch * f)));
    using var ms = new MemoryStream();
    var opts = new BitmapPropertySet { ["ImageQuality"] = new BitmapTypedValue((float)quality, Windows.Foundation.PropertyType.Single) };
    var enc = BitmapEncoder.CreateAsync(BitmapEncoder.JpegEncoderId, ms.AsRandomAccessStream(), opts).AsTask().GetAwaiter().GetResult();
    enc.SetSoftwareBitmap(b);
    if (f < 1 || w != b.PixelWidth || h != b.PixelHeight) {
      enc.BitmapTransform.ScaledWidth = sw; enc.BitmapTransform.ScaledHeight = sh;
      enc.BitmapTransform.InterpolationMode = BitmapInterpolationMode.Linear;   // Fant looks a little better and costs about twice as much
      enc.BitmapTransform.Bounds = new BitmapBounds { X = 0, Y = 0, Width = (uint)w, Height = (uint)h };
    }
    enc.FlushAsync().AsTask().GetAwaiter().GetResult();
    return ms.ToArray();
  }
  // A BGRA picture from bytes (the self-test's synthetic frames)
  public static SoftwareBitmap FromBgra(byte[] px, int w, int h) {
    return SoftwareBitmap.CreateCopyFromBuffer(System.Runtime.InteropServices.WindowsRuntime.WindowsRuntimeBufferExtensions.AsBuffer(px), BitmapPixelFormat.Bgra8, w, h, BitmapAlphaMode.Ignore);
  }

  // ---------- interop: a D3D11 device as WinRT's IDirect3DDevice, a capture item for an HWND, no yellow border ----------
  static unsafe IDirect3DDevice Device() {
    IntPtr d = IntPtr.Zero, ctx = IntPtr.Zero;
    int hr = D3D11CreateDevice(IntPtr.Zero, 1, IntPtr.Zero, 0x20, IntPtr.Zero, 0, 7, out d, out _, out ctx);   // HARDWARE, BGRA_SUPPORT, SDK_VERSION
    if (hr < 0) hr = D3D11CreateDevice(IntPtr.Zero, 5, IntPtr.Zero, 0x20, IntPtr.Zero, 0, 7, out d, out _, out ctx);   // WARP: no GPU driver (a VM)
    Marshal.ThrowExceptionForHR(hr);
    try {
      Guid iid = new("54ec77fa-1377-44e6-8c32-88fd5f44c84c");   // IDXGIDevice
      Marshal.ThrowExceptionForHR(Marshal.QueryInterface(d, in iid, out IntPtr dxgi));
      try {
        Marshal.ThrowExceptionForHR(CreateDirect3D11DeviceFromDXGIDevice(dxgi, out IntPtr insp));
        try { return WinRT.MarshalInterface<IDirect3DDevice>.FromAbi(insp); } finally { Marshal.Release(insp); }
      } finally { Marshal.Release(dxgi); }
    } finally { Marshal.Release(d); if (ctx != IntPtr.Zero) Marshal.Release(ctx); }
  }
  static unsafe GraphicsCaptureItem ItemFor(IntPtr hwnd) {
    var fac = WinRT.ActivationFactory.Get("Windows.Graphics.Capture.GraphicsCaptureItem");
    Guid iop = new("3628E81B-3CAC-4C60-B7F4-23CE0E0C3356"), iid = new("79C3F95B-31F7-4EC2-A464-632EF5D30760");   // IGraphicsCaptureItemInterop, IGraphicsCaptureItem
    Marshal.ThrowExceptionForHR(Marshal.QueryInterface(fac.ThisPtr, in iop, out IntPtr p));
    try {
      IntPtr item;
      var create = (delegate* unmanaged[Stdcall]<IntPtr, IntPtr, Guid*, IntPtr*, int>)(*(*(IntPtr**)p + 3));   // CreateForWindow, after IUnknown's 3
      Marshal.ThrowExceptionForHR(create(p, hwnd, &iid, &item));
      try { return GraphicsCaptureItem.FromAbi(item); } finally { Marshal.Release(item); }
    } finally { Marshal.Release(p); }
  }
  // Windows 11 (IGraphicsCaptureSession3.IsBorderRequired = false): no yellow frame around the shared window. Windows 10
  // has no such switch and always draws it; this SDK version doesn't project it, so it's set by hand.
  static unsafe void NoBorder(GraphicsCaptureSession s) {
    try {
      Guid iid = new("f2cdd966-22ae-5ea1-9596-3a289344c3be");
      if (Marshal.QueryInterface(((WinRT.IWinRTObject)s).NativeObject.ThisPtr, in iid, out IntPtr p) < 0) return;
      try { ((delegate* unmanaged[Stdcall]<IntPtr, byte, int>)(*(*(IntPtr**)p + 7)))(p, 0); } finally { Marshal.Release(p); }   // put_IsBorderRequired, after IInspectable's 6 and the getter
    } catch { }
  }
  [DllImport("d3d11.dll")] static extern int D3D11CreateDevice(IntPtr adapter, int driverType, IntPtr software, uint flags, IntPtr levels, uint nLevels, uint sdk, out IntPtr device, out int level, out IntPtr context);
  [DllImport("d3d11.dll")] static extern int CreateDirect3D11DeviceFromDXGIDevice(IntPtr dxgiDevice, out IntPtr graphicsDevice);
}

// A frame on the CPU: the bitmap and how much of it is the window (a pool buffer can be larger than a window that shrank)
public sealed class Pic : IDisposable {
  public SoftwareBitmap B; public int W, H;
  public void Dispose() { B?.Dispose(); }
}
