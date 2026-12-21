using System.Windows;
using System.Windows.Input;
using looklight.ViewModels;

namespace looklight.Views;

/// <summary>
/// 软件设置模态弹框：API Key、开机自启动和提问模板入口，两个标签页共用。
/// 保存 API Key 成功后由 <see cref="MainViewModel.ApiKeySaved"/> 触发自动关闭。
/// </summary>
public partial class SettingsDialog : Window
{
    private readonly MainViewModel _viewModel;

    public SettingsDialog(MainViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel;
        DataContext = viewModel;
        _viewModel.ApiKeySaved += OnApiKeySaved;
        Closed += (_, _) => _viewModel.ApiKeySaved -= OnApiKeySaved;
    }

    protected override void OnKeyDown(System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            Close();
            return;
        }

        base.OnKeyDown(e);
    }

    private void OnApiKeySaved(object? sender, EventArgs e) => Close();

    private void OnCloseClick(object sender, RoutedEventArgs e) => Close();

    private void OnConfigurePatternsClick(object sender, RoutedEventArgs e)
    {
        _viewModel.Ask.BeginEditing();
        var dialog = new AskPatternDialog(_viewModel.Ask) { Owner = this, Topmost = Topmost };
        dialog.ShowDialog();
    }
}
