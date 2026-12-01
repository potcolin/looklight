using System.Windows;

namespace looklight.Services.Interfaces;

/// <summary>程序注册的全局热键。</summary>
public enum Hotkey
{
    /// <summary>Alt+M：显示 / 隐藏主窗口。</summary>
    ToggleVisibility,

    /// <summary>Alt+L：把主窗口叫到前台并清空输入框。</summary>
    ClearInput
}

/// <summary>
/// 全局热键：Attach 到窗口后，按下热键触发 Pressed。
/// </summary>
public interface IHotkeyService
{
    event Action<Hotkey>? Pressed;
    void Attach(Window window);
    void Detach();
}
