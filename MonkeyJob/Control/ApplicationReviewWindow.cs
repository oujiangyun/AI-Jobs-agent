using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace MonkeyJob.Control;

internal sealed class ApplicationReviewWindow : Window
{
    private bool _resolved;

    public ApplicationReviewWindow(string title, string company, string source, string action,
        string resumeId, string url, string preview, DateTimeOffset expiresAt, Action<bool> onDecision)
    {
        Title = "确认求职申请";
        Width = 620;
        Height = 560;
        MinWidth = 520;
        MinHeight = 420;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ResizeMode = ResizeMode.CanResize;
        Background = Brushes.White;

        var root = new DockPanel { Margin = new Thickness(22) };
        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 16, 0, 0)
        };
        var reject = new Button { Content = "暂不投递", MinWidth = 105, Padding = new Thickness(14, 8, 14, 8), Margin = new Thickness(0, 0, 10, 0) };
        var approve = new Button { Content = "确认并允许提交", MinWidth = 140, Padding = new Thickness(14, 8, 14, 8), Background = new SolidColorBrush(Color.FromRgb(28, 110, 242)), Foreground = Brushes.White };
        reject.Click += (_, _) => Resolve(false);
        approve.Click += (_, _) => Resolve(true);
        buttons.Children.Add(reject);
        buttons.Children.Add(approve);
        DockPanel.SetDock(buttons, Dock.Bottom);
        root.Children.Add(buttons);

        var content = new StackPanel();
        // 审核窗口显示与申请记录对应的本地到期时刻。
        content.Children.Add(new TextBlock { Text = $"请核对实际平台动作后再批准。批准只针对下面这个岗位和当前页面。到期时间 {expiresAt.ToLocalTime():yyyy-MM-dd HH:mm:ss zzz}。", TextWrapping = TextWrapping.Wrap, Foreground = Brushes.DarkSlateGray, Margin = new Thickness(0, 0, 0, 14) });
        content.Children.Add(new TextBlock { Text = $"岗位：{title}\n公司：{company}\n平台：{source}\n动作：{action}\n平台简历：{resumeId}\n页面：{url}", TextWrapping = TextWrapping.Wrap, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 14) });
        content.Children.Add(new TextBlock { Text = "页面摘要（敏感字段已排除）：", FontWeight = FontWeights.Bold, Margin = new Thickness(0, 0, 0, 6) });
        content.Children.Add(new TextBox { Text = preview, IsReadOnly = true, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, MinHeight = 230, Padding = new Thickness(10), Background = new SolidColorBrush(Color.FromRgb(248, 249, 251)) });
        var scroll = new ScrollViewer { Content = content, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        root.Children.Add(scroll);
        Content = root;
        Closed += (_, _) =>
        {
            if (_resolved) return;
            _resolved = true;
            onDecision(false);
        };

        void Resolve(bool approved)
        {
            if (_resolved) return;
            _resolved = true;
            onDecision(approved);
            Close();
        }
    }
}
