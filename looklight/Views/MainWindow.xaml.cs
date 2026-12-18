using System.Windows;
using System.Windows.Threading;
using looklight.ViewModels;

namespace looklight.Views;

public partial class MainWindow : Window
{
    /// <summary>离屏幕边缘留一点缝，圆角窗口贴着边会显得被切掉。</summary>
    private const double EdgeMargin = 12;

    private MainViewModel? _viewModel;

    public MainWindow()
    {
        InitializeComponent();
        PositionAtBottomRight();
        Loaded += OnLoaded;
        Closed += OnClosed;
    }

    /// <summary>
    /// 默认停在主屏右下角。SystemParameters.WorkArea 已经排除了任务栏，
    /// 所以窗口下沿落在状态栏上方，不会把它挡住。
    /// </summary>
    private void PositionAtBottomRight()
    {
        var workArea = SystemParameters.WorkArea;

        Left = Math.Max(workArea.Left, workArea.Right - Width - EdgeMargin);
        Top = Math.Max(workArea.Top, workArea.Bottom - Height - EdgeMargin);
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (DataContext is not MainViewModel viewModel) return;

        _viewModel = viewModel;
        viewModel.SettingsRequested += OnSettingsRequested;

        // 首次运行还没配置 API Key 时，等主窗口显示出来后自动弹出设置对话框
        if (viewModel.NeedsApiKeySetup)
            Dispatcher.InvokeAsync(() => viewModel.OpenSettingsCommand.Execute(), DispatcherPriority.ApplicationIdle);
    }

    private void OnClosed(object? sender, EventArgs e)
    {
        if (_viewModel is not null)
            _viewModel.SettingsRequested -= OnSettingsRequested;
    }

    /// <summary>右上角齿轮或某页发现没配 API Key 时，打开模态设置对话框。</summary>
    private void OnSettingsRequested(object? sender, EventArgs e)
    {
        if (_viewModel is null) return;

        var dialog = new SettingsDialog(_viewModel) { Owner = this, Topmost = Topmost };
        dialog.ShowDialog();
    }

    /// <summary>ask 页「配置模板」按钮：打开模态的提问模板配置对话框。</summary>
    private void OnConfigurePatternsClick(object sender, RoutedEventArgs e)
    {
        if (_viewModel is null) return;

        _viewModel.Ask.BeginEditing();
        var dialog = new AskPatternDialog(_viewModel.Ask) { Owner = this, Topmost = Topmost };
        dialog.ShowDialog();
    }
}
