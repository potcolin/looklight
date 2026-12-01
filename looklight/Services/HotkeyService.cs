using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using looklight.Services.Interfaces;

namespace looklight.Services;

public sealed class HotkeyService : IHotkeyService
{
    private const int WmHotkey = 0x0312;
    private const uint ModAlt = 0x0001;

    /// <summary>
    /// 要注册的热键：id 用来在 WM_HOTKEY 里区分，VirtualKey 是虚拟键码
    /// （0x4D = M，0x4C = L），Label 只用于注册失败时的提示。
    /// </summary>
    private static readonly (int Id, Hotkey Hotkey, uint VirtualKey, string Label)[] Bindings =
    {
        (1, Hotkey.ToggleVisibility, 0x4D, "Alt+M"),
        (2, Hotkey.ClearInput, 0x4C, "Alt+L")
    };

    private readonly List<int> _registered = new();
    private IntPtr _hwnd;
    private HwndSource? _source;

    public event Action<Hotkey>? Pressed;

    public void Attach(Window window)
    {
        if (_source is not null) return;

        _hwnd = new WindowInteropHelper(window).Handle;
        _source = HwndSource.FromHwnd(_hwnd);
        if (_source is null) return;

        _source.AddHook(WndProc);

        // 逐个注册：一个被别的程序占用不该影响另一个继续生效
        var failed = new List<string>();
        foreach (var binding in Bindings)
        {
            if (RegisterHotKey(_hwnd, binding.Id, ModAlt, binding.VirtualKey))
                _registered.Add(binding.Id);
            else
                failed.Add(binding.Label);
        }

        if (failed.Count > 0)
            System.Windows.MessageBox.Show($"{string.Join("、", failed)} 全局热键注册失败，可能已被其他程序占用。", "looklight");
    }

    public void Detach()
    {
        foreach (var id in _registered)
            UnregisterHotKey(_hwnd, id);
        _registered.Clear();

        _source?.RemoveHook(WndProc);
        _source = null;
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg != WmHotkey) return IntPtr.Zero;

        var id = (int)wParam;
        foreach (var binding in Bindings)
        {
            if (binding.Id != id) continue;

            Pressed?.Invoke(binding.Hotkey);
            handled = true;
            break;
        }

        return IntPtr.Zero;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool UnregisterHotKey(IntPtr hWnd, int id);
}
