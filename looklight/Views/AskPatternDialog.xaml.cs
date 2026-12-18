using System.Windows;
using System.Windows.Input;
using looklight.ViewModels;

namespace looklight.Views;

/// <summary>
/// 提问模板配置模态弹框：左边列出全部模板（名称 + 使用次数），右边编辑选中模板，
/// 支持新建、保存、删除。关闭后 ask 页下拉框直接使用同一份 Patterns / SelectedPattern。
/// </summary>
public partial class AskPatternDialog : Window
{
    public AskPatternDialog(AskViewModel viewModel)
    {
        InitializeComponent();
        DataContext = viewModel;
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

    private void OnCloseClick(object sender, RoutedEventArgs e) => Close();
}
