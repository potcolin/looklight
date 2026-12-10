using System.Windows;

namespace looklight.Views;

public partial class MainWindow : Window
{
    /// <summary>离屏幕边缘留一点缝，圆角窗口贴着边会显得被切掉。</summary>
    private const double EdgeMargin = 12;

    public MainWindow()
    {
        InitializeComponent();
        PositionAtBottomRight();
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
}
