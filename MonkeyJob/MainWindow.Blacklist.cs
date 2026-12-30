using System.Windows;
using System.Windows.Controls;

namespace MonkeyJob;

public partial class MainWindow
{
    private async void WorkbenchBlacklist_Click(object sender, RoutedEventArgs e)
    {
        if (workbenchJobs.SelectedItem is not WorkbenchJob job) return;
        var platform = job.SourceId == "boss" ? "Boss直聘" : ResolveBrowserOperations(job.SourceId)?.Site.DisplayName;
        var company = NormalizeCompany(job.Company, job.Location);
        if (platform == null || company.Length == 0) return;

        if (MessageBox.Show(this, $"把「{company}」加入「{platform}」的公司黑名单？",
                "添加公司黑名单", MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK)
            return;

        await RunWorkbenchActionAsync(async () =>
        {
            await SaveBlacklistCompanyAsync(platform, company);
            if (workbenchJobs.ItemsSource is IEnumerable<WorkbenchJob> rows)
                workbenchJobs.ItemsSource = rows.Where(row => row.SourceId != job.SourceId ||
                    !company.Equals(NormalizeCompany(row.Company, row.Location), StringComparison.OrdinalIgnoreCase)).ToArray();
            workbenchNotice.Text = $"已将「{company}」加入{platform}黑名单。";
        });
    }

    private async void AddBlacklistCompany_Click(object sender, RoutedEventArgs e)
    {
        var platform = GetSelectedPlatformNameFromComboBox();
        var prompt = new Window
        {
            Owner = this, Title = "添加公司黑名单", Width = 420, SizeToContent = SizeToContent.Height,
            ResizeMode = ResizeMode.NoResize, WindowStartupLocation = WindowStartupLocation.CenterOwner
        };
        var root = new StackPanel { Margin = new Thickness(18) };
        var input = new TextBox { Margin = new Thickness(0, 8, 0, 12), Padding = new Thickness(6) };
        var actions = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        var add = new Button { Content = "添加", IsDefault = true, IsEnabled = false, Padding = new Thickness(16, 5, 16, 5) };
        input.TextChanged += (_, _) => add.IsEnabled = !string.IsNullOrWhiteSpace(input.Text);
        add.Click += (_, _) => prompt.DialogResult = true;
        actions.Children.Add(new Button
        {
            Content = "取消", IsCancel = true, Margin = new Thickness(0, 0, 8, 0), Padding = new Thickness(16, 5, 16, 5)
        });
        actions.Children.Add(add);
        root.Children.Add(new TextBlock { Text = $"请输入「{platform}」上的公司全名。" });
        root.Children.Add(input);
        root.Children.Add(actions);
        prompt.Content = root;
        prompt.Loaded += (_, _) => input.Focus();
        if (prompt.ShowDialog() != true) return;

        try
        {
            var company = NormalizeCompany(input.Text, null);
            await SaveBlacklistCompanyAsync(platform, company);
            MessageBox.Show(this, $"已将「{company}」加入{platform}黑名单。", "公司黑名单");
            btnRefreshStats_Click(this, e);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"添加失败：{ex.Message}", "公司黑名单", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    // 保持与搜索、投递前校验、独立运行共用同一数据库记录。
    private async Task SaveBlacklistCompanyAsync(string platform, string company)
    {
        var repository = _dataManager?.GetRepository() ?? throw new InvalidOperationException("投递数据库未就绪。");
        var platformId = await repository.GetOrCreatePlatformIdAsync(platform);
        await repository.AddBlacklistCompanyAsync(platformId, company);
        AppendLog($"已维护{platform}公司黑名单：{company}");
    }
}
