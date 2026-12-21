using System.Windows;
using System.Windows.Input;
using KeyEventArgs = System.Windows.Input.KeyEventArgs;

namespace looklight.Behaviors;

/// <summary>
/// 多行 TextBox 会先吃掉 Enter，元素上的 KeyBinding 拦不到 Ctrl+Enter；
/// 用附加属性在 PreviewKeyDown 里接管 Ctrl+Enter 并执行命令，Enter 仍留给换行。
/// </summary>
public static class SubmitKeyBehavior
{
    /// <summary>按下 Ctrl+Enter 时要执行的命令。</summary>
    public static readonly DependencyProperty CommandProperty = DependencyProperty.RegisterAttached(
        "Command", typeof(ICommand), typeof(SubmitKeyBehavior), new PropertyMetadata(null, OnCommandChanged));

    public static ICommand? GetCommand(DependencyObject d) => (ICommand?)d.GetValue(CommandProperty);
    public static void SetCommand(DependencyObject d, ICommand? value) => d.SetValue(CommandProperty, value);

    private static void OnCommandChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not UIElement element) return;

        element.PreviewKeyDown -= OnPreviewKeyDown;
        if (e.NewValue is not null)
            element.PreviewKeyDown += OnPreviewKeyDown;
    }

    private static void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (sender is not UIElement element) return;
        if (e.Key != Key.Enter || Keyboard.Modifiers != ModifierKeys.Control) return;

        // 无论命令能否执行都要拦下，避免 Ctrl+Enter 被 TextBox 当成换行
        if (GetCommand(element) is { } command && command.CanExecute(null))
            command.Execute(null);
        e.Handled = true;
    }
}
