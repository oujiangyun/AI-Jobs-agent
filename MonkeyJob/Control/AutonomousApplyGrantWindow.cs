using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace MonkeyJob.Control;

/// <summary>由用户填写并确认本次自主投递额度。</summary>
internal sealed class AutonomousApplyGrantWindow : Window
{
    public int SubmissionLimit { get; private set; }

    public AutonomousApplyGrantWindow(int durationMinutes, string? job51Attachment)
    {
        Title = "授权 AI 自主投递";
        Width = 460;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        var root = new StackPanel { Margin = new Thickness(20) };
        var attachmentDescription = string.IsNullOrWhiteSpace(job51Attachment)
            ? "51job 将在保存默认附件后可用。"
            : $"51job 当前配置的附件是「{job51Attachment}」。";
        root.Children.Add(new TextBlock
        {
            Text = $"允许当前 Windows 用户的本地 CLI 在 {durationMinutes} 分钟内自主投递智联和 51job。两个平台共用本次额度。智联使用默认在线简历，51job 使用设置中的默认附件。{attachmentDescription}你可以随时撤销，关闭 WPF 后授权失效。",
            TextWrapping = TextWrapping.Wrap
        });

        var limit = new TextBox { MinHeight = 28, Padding = new Thickness(4), Margin = new Thickness(0, 4, 0, 4) };
        root.Children.Add(new Label { Content = "本次最多投递次数", Target = limit, Padding = new Thickness(0), Margin = new Thickness(0, 14, 0, 0) });
        root.Children.Add(limit);

        var error = new TextBlock { Foreground = Brushes.Firebrick, TextWrapping = TextWrapping.Wrap };
        root.Children.Add(error);

        var actions = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 14, 0, 0)
        };
        var cancel = new Button { Content = "取消", IsCancel = true, MinWidth = 72, Padding = new Thickness(8, 5, 8, 5), Margin = new Thickness(0, 0, 8, 0) };
        var approve = new Button { Content = "确认授权", IsDefault = true, IsEnabled = false, MinWidth = 94, Padding = new Thickness(8, 5, 8, 5) };
        actions.Children.Add(cancel);
        actions.Children.Add(approve);
        root.Children.Add(actions);
        Content = root;
        Loaded += (_, _) => limit.Focus();

        // 额度由用户明确填写；空值、零、负数以及非整数均不能开启授权。
        limit.TextChanged += (_, _) =>
        {
            approve.IsEnabled = int.TryParse(limit.Text, out var value) && value > 0;
            error.Text = approve.IsEnabled || string.IsNullOrWhiteSpace(limit.Text) ? "" : "请输入大于零的整数。";
        };
        approve.Click += (_, _) =>
        {
            if (!int.TryParse(limit.Text, out var value) || value <= 0) return;
            SubmissionLimit = value;
            DialogResult = true;
        };
    }
}
