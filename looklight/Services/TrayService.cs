using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows;
using looklight.Services.Interfaces;
using Forms = System.Windows.Forms;

namespace looklight.Services;

public sealed class TrayService : ITrayService
{
    /// <summary>与 csproj 里的 &lt;Resource Include="Resource\colin.ico" /&gt; 对应。</summary>
    private const string TrayIconUri = "pack://application:,,,/Resource/colin.ico";

    private Forms.NotifyIcon? _icon;
    private Icon? _iconImage;

    public bool IsExiting { get; private set; }
    public event Action? ShowRequested;
    public event Action? ExitRequested;

    public void Attach(Window window)
    {
        if (_icon is not null) return;

        var menu = new Forms.ContextMenuStrip();
        menu.Items.Add("显示主窗口", null, (_, _) => ShowRequested?.Invoke());
        menu.Items.Add("退出", null, (_, _) =>
        {
            IsExiting = true;
            ExitRequested?.Invoke();
        });

        _iconImage = LoadIcon();
        _icon = new Forms.NotifyIcon
        {
            Icon = _iconImage,
            Text = "looklight（Alt+M 唤醒）",
            ContextMenuStrip = menu,
            Visible = true
        };
        _icon.DoubleClick += (_, _) => ShowRequested?.Invoke();
    }

    public void Dispose()
    {
        if (_icon is null) return;
        _icon.Visible = false;
        _icon.Dispose();
        _icon = null;

        _iconImage?.Dispose();
        _iconImage = null;
    }

    /// <summary>
    /// 读程序集里的 colin.ico 作为托盘图标。ico 只有一帧 256x256，
    /// 直接交给 NotifyIcon 会由外壳粗糙缩小，这里按托盘尺寸自己缩放。
    /// </summary>
    private static Icon LoadIcon()
    {
        try
        {
            var resource = System.Windows.Application.GetResourceStream(new Uri(TrayIconUri, UriKind.Absolute));
            if (resource is not null)
            {
                using var stream = resource.Stream;
                using var source = new Icon(stream);
                var size = Forms.SystemInformation.SmallIconSize;
                using var bitmap = new Bitmap(size.Width, size.Height);
                using (var graphics = Graphics.FromImage(bitmap))
                {
                    graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    graphics.PixelOffsetMode = PixelOffsetMode.HighQuality;
                    graphics.DrawImage(source.ToBitmap(), 0, 0, size.Width, size.Height);
                }

                var handle = bitmap.GetHicon();
                try
                {
                    using var icon = Icon.FromHandle(handle);
                    return (Icon)icon.Clone();
                }
                finally
                {
                    DestroyIcon(handle);
                }
            }
        }
        catch (Exception)
        {
            // 资源缺失或图标损坏时退回系统图标，托盘功能本身不能丢
        }

        return (Icon)SystemIcons.Application.Clone();
    }

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyIcon(IntPtr handle);
}
