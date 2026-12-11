using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace Dakhl.Desktop.Infrastructure;

/// <summary>
/// Minimal Win32 tray icon (no WinForms dependency). Shows the app icon in the
/// notification area and raises callbacks for click/double-click.
/// </summary>
internal sealed class TrayNotifier : IDisposable
{
    private const int WM_APP_TRAY = 0x8000 + 1;
    private const int WM_LBUTTONUP = 0x0202;
    private const int WM_RBUTTONUP = 0x0205;
    private const int WM_LBUTTONDBLCLK = 0x0203;

    private const int NIM_ADD = 0x00000000;
    private const int NIM_MODIFY = 0x00000001;
    private const int NIM_DELETE = 0x00000002;
    private const int NIF_MESSAGE = 0x00000001;
    private const int NIF_ICON = 0x00000002;
    private const int NIF_TIP = 0x00000004;
    private const int NIF_INFO = 0x00000010;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct NOTIFYICONDATA
    {
        public int cbSize;
        public IntPtr hWnd;
        public int uID;
        public int uFlags;
        public int uCallbackMessage;
        public IntPtr hIcon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string szTip;
        public int dwState;
        public int dwStateMask;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)]
        public string szInfo;
        public int uTimeoutOrVersion;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)]
        public string szInfoTitle;
        public int dwInfoFlags;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern bool Shell_NotifyIcon(int dwMessage, ref NOTIFYICONDATA lpData);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr ExtractIcon(IntPtr hInst, string lpszExeFileName, int nIconIndex);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool DestroyIcon(IntPtr hIcon);

    private readonly HwndSource _source;
    private readonly IntPtr _icon;
    private NOTIFYICONDATA _data;
    private bool _added;

    public event Action? Clicked;
    public event Action? DoubleClicked;
    public event Action? RightClicked;

    public TrayNotifier(string tooltip)
    {
        var parameters = new HwndSourceParameters("DakhlTray")
        {
            Width = 0,
            Height = 0,
            PositionX = 0,
            PositionY = 0,
            WindowStyle = unchecked((int)0x80000000) // WS_POPUP
        };
        _source = new HwndSource(parameters);
        _source.AddHook(WndProc);

        var exe = Environment.ProcessPath ?? "";
        _icon = string.IsNullOrWhiteSpace(exe) ? IntPtr.Zero : ExtractIcon(IntPtr.Zero, exe, 0);
        if (_icon == IntPtr.Zero || _icon == new IntPtr(1))
            _icon = IntPtr.Zero;

        _data = new NOTIFYICONDATA
        {
            cbSize = Marshal.SizeOf<NOTIFYICONDATA>(),
            hWnd = _source.Handle,
            uID = 1,
            uFlags = NIF_MESSAGE | NIF_ICON | NIF_TIP,
            uCallbackMessage = WM_APP_TRAY,
            hIcon = _icon,
            szTip = tooltip.Length > 127 ? tooltip[..127] : tooltip,
            szInfo = "",
            szInfoTitle = ""
        };
        _added = Shell_NotifyIcon(NIM_ADD, ref _data);
    }

    public void ShowBalloon(string title, string message)
    {
        if (!_added) return;
        _data.uFlags = NIF_MESSAGE | NIF_ICON | NIF_TIP | NIF_INFO;
        _data.szInfoTitle = title.Length > 63 ? title[..63] : title;
        _data.szInfo = message.Length > 255 ? message[..255] : message;
        _data.dwInfoFlags = 1; // NIIF_INFO
        Shell_NotifyIcon(NIM_MODIFY, ref _data);
        // reset flags
        _data.uFlags = NIF_MESSAGE | NIF_ICON | NIF_TIP;
        _data.szInfo = "";
        _data.szInfoTitle = "";
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WM_APP_TRAY)
        {
            var mouse = lParam.ToInt32();
            if (mouse == WM_LBUTTONUP) Clicked?.Invoke();
            else if (mouse == WM_LBUTTONDBLCLK) DoubleClicked?.Invoke();
            else if (mouse == WM_RBUTTONUP) RightClicked?.Invoke();
            handled = true;
        }
        return IntPtr.Zero;
    }

    public void Dispose()
    {
        if (_added)
        {
            Shell_NotifyIcon(NIM_DELETE, ref _data);
            _added = false;
        }
        _source.RemoveHook(WndProc);
        _source.Dispose();
        if (_icon != IntPtr.Zero) DestroyIcon(_icon);
    }
}
