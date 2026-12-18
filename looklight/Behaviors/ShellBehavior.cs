using System.ComponentModel;
using System.Windows;
using looklight.Services.Interfaces;
using looklight.ViewModels;
using Prism;
using Prism.Ioc;

namespace looklight.Behaviors;

/// <summary>
/// Shell 生命周期行为：通过附加属性挂接到主窗口，
/// 统一负责全局热键、托盘、关闭入托盘、显隐切换等窗口级逻辑，
/// 使视图 code-behind 保持干净。
/// </summary>
public static class ShellBehavior
{
    public static readonly DependencyProperty EnabledProperty = DependencyProperty.RegisterAttached(
        "Enabled", typeof(bool), typeof(ShellBehavior), new PropertyMetadata(false, OnEnabledChanged));

    public static bool GetEnabled(DependencyObject d) => (bool)d.GetValue(EnabledProperty);
    public static void SetEnabled(DependencyObject d, bool value) => d.SetValue(EnabledProperty, value);

    private static void OnEnabledChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not Window window || e.NewValue is not true) return;

        var container = ContainerLocator.Container;
        var hotkey = container.Resolve<IHotkeyService>();
        var tray = container.Resolve<ITrayService>();

        void OnHotkeyPressed(Hotkey action)
        {
            // Alt+L 清空输入，其余（Alt+M）是显示 / 隐藏切换
            if (action == Hotkey.ClearInput)
                ClearInput(window);
            else
                ToggleVisibility(window);
        }

        void OnShowRequested() => Show(window);

        void OnExitRequested() => window.Close();

        // HWND 就绪后才能注册全局热键；托盘一并挂上
        void OnSourceInitialized(object? sender, EventArgs args)
        {
            hotkey.Attach(window);
            tray.Attach(window);
        }

        void OnClosing(object? sender, CancelEventArgs args)
        {
            if (!tray.IsExiting)
            {
                // 关闭按钮 = 最小化到托盘
                args.Cancel = true;
                window.Hide();
            }
        }

        void OnClosed(object? sender, EventArgs args)
        {
            window.SourceInitialized -= OnSourceInitialized;
            window.Closing -= OnClosing;
            window.Closed -= OnClosed;
            hotkey.Pressed -= OnHotkeyPressed;

            tray.ShowRequested -= OnShowRequested;
            tray.ExitRequested -= OnExitRequested;
            hotkey.Detach();
            if (tray.IsExiting) tray.Dispose();
        }

        window.SourceInitialized += OnSourceInitialized;
        window.Closing += OnClosing;
        window.Closed += OnClosed;
        hotkey.Pressed += OnHotkeyPressed;
        tray.ShowRequested += OnShowRequested;
        tray.ExitRequested += OnExitRequested;
    }

    /// <summary>Alt+M：显示 / 隐藏切换。</summary>
    private static void ToggleVisibility(Window window)
    {
        if (window.IsVisible && window.IsActive)
            window.Hide();
        else
            Show(window);
    }

    /// <summary>Alt+L：把窗口叫到前台、清空所有标签页的输入框，光标留在当前页的输入框里。</summary>
    private static void ClearInput(Window window)
    {
        // 各输入框都双向绑定在 ViewModel 上，直接给 TextBox.Text 赋值会顶掉绑定；
        // 走 ViewModel 清空，顺带把输入校验的错误提示一起收掉
        if (window.DataContext is MainViewModel viewModel)
        {
            viewModel.InputText = "";
            viewModel.Sentence.InputText = "";
            viewModel.Ask.InputText = "";
        }

        Show(window);
    }

    private static void Show(Window window)
    {
        window.Show();
        window.WindowState = WindowState.Normal;
        window.Activate();

        // 焦点交给当前标签页的输入框：其他页的输入框在没选中时不在可视树里，抢不到焦点
        // （项目同时引用了 WinForms，TabControl 必须写全名才能和 Forms 的重名类型区分开）
        var inputName = window.FindName("FeatureTabs") is System.Windows.Controls.TabControl tabs
            ? tabs.SelectedIndex switch
            {
                1 => "SentenceInputBox",
                2 => "AskInputBox",
                _ => "InputBox"
            }
            : "InputBox";

        if (window.FindName(inputName) is System.Windows.Controls.TextBox input)
        {
            input.Focus();
            input.SelectAll();
        }
    }
}
