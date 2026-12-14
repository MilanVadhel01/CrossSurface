using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

namespace CrossSurface.Win32;

/// <summary>
/// Watches the Windows clipboard via AddClipboardFormatListener on a dedicated message-only
/// window and supports setting clipboard text safely with SHA-256 loop deduplication.
/// </summary>
public sealed class ClipboardWatcherService : IDisposable
{
    private readonly object _hashGate = new();
    private Thread? _thread;
    private uint _threadId;
    private IntPtr _hwnd;
    private NativeMethods.WndProcDelegate? _wndProc;
    private byte[]? _lastHash;
    private volatile bool _disposed;

    public event Action<string>? LocalClipboardTextChanged;
    public event Action<string>? DiagnosticLog;

    public void Start()
    {
        if (_disposed) throw new ObjectDisposedException(nameof(ClipboardWatcherService));
        if (_thread != null) return;

        using var ready = new ManualResetEventSlim(false);
        _thread = new Thread(() =>
        {
            try
            {
                _threadId = NativeMethods.GetCurrentThreadId();
                CreateListenerWindow();
                ready.Set();
                while (NativeMethods.GetMessageW(out var msg, IntPtr.Zero, 0, 0) > 0)
                {
                    NativeMethods.TranslateMessage(ref msg);
                    NativeMethods.DispatchMessageW(ref msg);
                }
            }
            catch (Exception ex)
            {
                DiagnosticLog?.Invoke($"Clipboard watcher error: {ex.Message}");
                ready.Set();
            }
            finally
            {
                if (_hwnd != IntPtr.Zero)
                {
                    NativeMethods.RemoveClipboardFormatListener(_hwnd);
                    NativeMethods.DestroyWindow(_hwnd);
                    _hwnd = IntPtr.Zero;
                }
            }
        })
        {
            IsBackground = true,
            Name = "CrossSurface.ClipboardWatcher"
        };

        _thread.SetApartmentState(ApartmentState.STA);
        _thread.Start();
        ready.Wait();
    }

    public bool TryApplyRemoteText(string text)
    {
        if (string.IsNullOrEmpty(text)) return false;
        byte[] hash = ComputeUtf8Hash(text);

        lock (_hashGate)
        {
            if (_lastHash != null && _lastHash.AsSpan().SequenceEqual(hash))
            {
                return false;
            }
            _lastHash = hash;
        }

        return TrySetClipboardUnicodeText(text);
    }

    private void CreateListenerWindow()
    {
        IntPtr hInstance = NativeMethods.GetModuleHandleW(null);
        string className = $"CrossSurfaceClipboard_{Environment.ProcessId}";
        _wndProc = WndProc;

        var wc = new NativeMethods.WNDCLASSEXW
        {
            cbSize = (uint)Marshal.SizeOf<NativeMethods.WNDCLASSEXW>(),
            lpfnWndProc = _wndProc,
            hInstance = hInstance,
            lpszClassName = className
        };

        NativeMethods.RegisterClassExW(ref wc);
        _hwnd = NativeMethods.CreateWindowExW(
            0,
            className,
            "CrossSurfaceClipboard",
            0,
            0, 0, 0, 0,
            NativeMethods.HWND_MESSAGE,
            IntPtr.Zero,
            hInstance,
            IntPtr.Zero);

        if (_hwnd != IntPtr.Zero)
        {
            NativeMethods.AddClipboardFormatListener(_hwnd);
        }
    }

    private IntPtr WndProc(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam)
    {
        if (msg == NativeMethods.WM_CLIPBOARDUPDATE)
        {
            HandleClipboardUpdated();
            return IntPtr.Zero;
        }
        return NativeMethods.DefWindowProcW(hWnd, msg, wParam, lParam);
    }

    private void HandleClipboardUpdated()
    {
        if (!TryGetClipboardUnicodeText(out string? text) || string.IsNullOrEmpty(text))
        {
            return;
        }

        if (Encoding.UTF8.GetByteCount(text) > 512 * 1024)
        {
            return;
        }

        byte[] hash = ComputeUtf8Hash(text);
        lock (_hashGate)
        {
            if (_lastHash != null && _lastHash.AsSpan().SequenceEqual(hash))
            {
                return;
            }
            _lastHash = hash;
        }

        LocalClipboardTextChanged?.Invoke(text);
    }

    private static bool TryGetClipboardUnicodeText(out string? text)
    {
        text = null;
        if (!NativeMethods.IsClipboardFormatAvailable(NativeMethods.CF_UNICODETEXT))
        {
            return false;
        }

        for (int attempt = 0; attempt < 5; attempt++)
        {
            if (NativeMethods.OpenClipboard(IntPtr.Zero))
            {
                try
                {
                    IntPtr hData = NativeMethods.GetClipboardData(NativeMethods.CF_UNICODETEXT);
                    if (hData == IntPtr.Zero) return false;
                    IntPtr ptr = NativeMethods.GlobalLock(hData);
                    if (ptr == IntPtr.Zero) return false;
                    try
                    {
                        text = Marshal.PtrToStringUni(ptr);
                        return text != null;
                    }
                    finally
                    {
                        NativeMethods.GlobalUnlock(hData);
                    }
                }
                finally
                {
                    NativeMethods.CloseClipboard();
                }
            }
            Thread.Sleep(10);
        }
        return false;
    }

    private static bool TrySetClipboardUnicodeText(string text)
    {
        byte[] bytes = Encoding.Unicode.GetBytes(text + '\0');
        for (int attempt = 0; attempt < 5; attempt++)
        {
            if (NativeMethods.OpenClipboard(IntPtr.Zero))
            {
                IntPtr hMem = IntPtr.Zero;
                try
                {
                    NativeMethods.EmptyClipboard();
                    hMem = NativeMethods.GlobalAlloc(NativeMethods.GMEM_MOVEABLE, (UIntPtr)bytes.Length);
                    if (hMem == IntPtr.Zero) return false;

                    IntPtr ptr = NativeMethods.GlobalLock(hMem);
                    if (ptr == IntPtr.Zero)
                    {
                        NativeMethods.GlobalFree(hMem);
                        return false;
                    }

                    Marshal.Copy(bytes, 0, ptr, bytes.Length);
                    NativeMethods.GlobalUnlock(hMem);

                    if (NativeMethods.SetClipboardData(NativeMethods.CF_UNICODETEXT, hMem) == IntPtr.Zero)
                    {
                        NativeMethods.GlobalFree(hMem);
                        return false;
                    }
                    hMem = IntPtr.Zero; // Owned by Windows after SetClipboardData succeeds
                    return true;
                }
                finally
                {
                    if (hMem != IntPtr.Zero) NativeMethods.GlobalFree(hMem);
                    NativeMethods.CloseClipboard();
                }
            }
            Thread.Sleep(10);
        }
        return false;
    }

    private static byte[] ComputeUtf8Hash(string text) => SHA256.HashData(Encoding.UTF8.GetBytes(text));

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        if (_threadId != 0)
        {
            NativeMethods.PostThreadMessageW(_threadId, NativeMethods.WM_QUIT, IntPtr.Zero, IntPtr.Zero);
        }
        _thread?.Join(TimeSpan.FromSeconds(1));
    }
}
