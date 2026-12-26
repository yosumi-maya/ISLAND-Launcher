using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Threading;
using BlockDock.Core;
using Island.Core;

namespace Island.App;

public partial class MainWindow
{
    private (Button Button, TextBlock Dot, string Title, string Hint, FrameworkElement[] Panels)[] settingsSections = [];
    private object?[][] savedSettingsFields = [];
    private bool resettingSettings;
    private readonly DispatcherTimer settingsToastTimer = new() { Interval = TimeSpan.FromSeconds(3) };

    private void InitializeSettingsWorkspace()
    {
        settingsToastTimer.Tick += (_, _) => HideSettingsFeedback();
        Closed += (_, _) => settingsToastTimer.Stop();
        settingsSections =
        [
            Section("外观与界面行为", "强调色、深色模式、纸娃娃与启动栏动画", PresetThemesSection, BehaviorSection),
            Section("Java", "运行时检测、选择与自动下载", JavaSection),
            Section("内存", "分配与启动前清理", GlobalMemoryCard),
            Section("JVM 参数", "启动参数、垃圾回收与兼容开关", JvmSection),
            Section("下载", "下载源与并行数", DownloadsSection)
        ];
        for (var index = 0; index < settingsSections.Length; index++)
        {
            var section = index;
            var button = settingsSections[index].Button;
            button.Click += (_, _) => SelectSettingsSection(section);
            SettingsSections.Children.Add(button);
        }
        SettingsPage.AddHandler(TextBox.TextChangedEvent, new TextChangedEventHandler((_, _) => RefreshSettingsDraft()));
        SettingsPage.AddHandler(Selector.SelectionChangedEvent, new SelectionChangedEventHandler((_, _) => RefreshSettingsDraft()));
        SettingsPage.AddHandler(ToggleButton.CheckedEvent, new RoutedEventHandler((_, _) => RefreshSettingsDraft()));
        SettingsPage.AddHandler(ToggleButton.UncheckedEvent, new RoutedEventHandler((_, _) => RefreshSettingsDraft()));
        SettingsPage.AddHandler(Slider.ValueChangedEvent, new RoutedPropertyChangedEventHandler<double>((_, _) => RefreshSettingsDraft()));
        PreviewKeyDown += (_, e) =>
        {
            if (!SettingsWorkspace.IsVisible) return;
            if (e.Key == Key.S && Keyboard.Modifiers == ModifierKeys.Control && SaveSettingsButton.IsEnabled)
            { SaveSettings(SaveSettingsButton, e); e.Handled = true; }
            else if (e.Key == Key.Escape && DiscardSettingsButton.IsEnabled)
            { DiscardSettings(DiscardSettingsButton, e); e.Handled = true; }
        };
        SetSettingsBaseline();
        SelectSettingsSection(0);
    }

    private (Button, TextBlock, string, string, FrameworkElement[]) Section(string title, string hint, params FrameworkElement[] panels)
    {
        var dot = new TextBlock { Text = "●", FontSize = 9, Visibility = Visibility.Collapsed, VerticalAlignment = VerticalAlignment.Center };
        ControlMotion.SetReveal(dot, true);
        dot.SetResourceReference(TextBlock.ForegroundProperty, "AccentInk");
        var row = new DockPanel(); DockPanel.SetDock(dot, Dock.Right); row.Children.Add(dot);
        row.Children.Add(new TextBlock { Text = title });
        var button = new Button { Content = row, HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Padding = new Thickness(10, 8, 10, 8), Margin = new Thickness(0, 0, 0, 4), Style = (Style)FindResource("Quiet") };
        System.Windows.Automation.AutomationProperties.SetName(button, title);
        return (button, dot, title, hint, panels);
    }

    internal void SelectSettingsSection(int index)
    {
        for (var i = 0; i < settingsSections.Length; i++)
        {
            var selected = i == index;
            var section = settingsSections[i];
            foreach (var panel in section.Panels) panel.Visibility = selected ? Visibility.Visible : Visibility.Collapsed;
            if (selected) section.Button.SetResourceReference(Control.BackgroundProperty, "AccentSelection");
            else section.Button.ClearValue(Control.BackgroundProperty);
            section.Button.SetResourceReference(Control.ForegroundProperty, selected ? "AccentSelectionInk" : "Ink");
            section.Button.FontWeight = selected ? FontWeights.SemiBold : FontWeights.Normal;
            System.Windows.Automation.AutomationProperties.SetItemStatus(section.Button, selected ? "当前分组" : "");
        }
        var current = settingsSections[index];
        SettingsSectionTitle.Text = current.Title;
        SettingsSectionHint.Text = current.Hint;
        SettingsSectionMode.Text = index == 0 ? "立即生效" : "需保存";
        SettingsSectionMode.SetResourceReference(TextBlock.ForegroundProperty, index == 0 ? "AccentInk" : "Muted");
        SettingsSectionBadge.SetResourceReference(Border.BackgroundProperty, index == 0 ? "AccentSoft" : "SelectionBackground");
        SettingsPage.ScrollToTop();
        PageTransitions.Enter(SettingsPage, duration: TimeSpan.FromMilliseconds(280));
    }

    private object?[][] SettingsFields() =>
    [
        [],
        [ReadJavaValue(), AutoDownloadJavaBox.IsChecked, ReadJavaVendor(), ReadJavaSource()],
        [GlobalMemoryEditor.Automatic, GlobalMemoryEditor.ManualMemoryMb, CleanMemoryBeforeLaunchBox.IsChecked],
        globalJvm.DraftFields(),
        [SourceBox.SelectedValue, DownloadParallelBox.SelectedItem]
    ];

    private void SetSettingsBaseline()
    {
        savedSettingsFields = SettingsFields();
        RefreshSettingsDraft();
    }

    private void RefreshSettingsDraft(string? message = null, bool error = false)
    {
        if (resettingSettings || savedSettingsFields.Length == 0) return;
        var fields = SettingsFields();
        var count = 0;
        for (var i = 0; i < fields.Length; i++)
        {
            var changes = fields[i].Zip(savedSettingsFields[i]).Count(pair => !Equals(pair.First, pair.Second));
            count += changes;
            settingsSections[i].Dot.Visibility = changes > 0 ? Visibility.Visible : Visibility.Collapsed;
        }
        SaveSettingsButton.IsEnabled = DiscardSettingsButton.IsEnabled = count > 0;
        SettingsSaveState.Text = message ?? (count == 0 ? "当前没有未保存的改动" : $"{count} 项未保存的改动");
        SettingsSaveState.SetResourceReference(TextBlock.ForegroundProperty, error ? "DangerInk" : "Muted");
    }

    private void BackFromSettings(object sender, RoutedEventArgs e) => NavLibrary.IsChecked = true;

    internal void ShowSettingsFeedback(string message, bool error = false)
    {
        SettingsToastText.Text = message;
        SettingsToastText.SetResourceReference(TextBlock.ForegroundProperty, error ? "DangerInk" : "Ink");
        SettingsToast.Visibility = Visibility.Visible;
        ControlMotion.Fade(SettingsToast, .15, settingsToastTimer.Interval);
        settingsToastTimer.Stop(); settingsToastTimer.Start();
    }

    private void HideSettingsFeedback()
    {
        settingsToastTimer.Stop(); SettingsToast.Visibility = Visibility.Collapsed;
        SettingsToast.BeginAnimation(OpacityProperty, null);
    }

    private void DiscardSettings(object sender, RoutedEventArgs e)
    {
        resettingSettings = true;
        try
        {
            ApplyJavaChoices(JavaRuntimes.Snapshot().Items, state.JavaPath);
            AutoDownloadJavaBox.IsChecked = state.AutoDownloadJava;
            JavaVendorBox.SelectedValue = state.JavaDownloadVendor;
            JavaSourceBox.SelectedValue = state.JavaSource;
            GlobalMemoryEditor.Load(state.AutoMemory, state.MemoryMb, Selected?.RuntimeDirectory);
            CleanMemoryBeforeLaunchBox.IsChecked = state.CleanMemoryBeforeLaunch;
            globalJvm.Load(state.Jvm);
            SourceBox.SelectedValue = state.Source;
            DownloadParallelBox.SelectedItem = state.DownloadSettings().ParallelDownloads;
        }
        finally { resettingSettings = false; }
        SetSettingsBaseline();
        RefreshSettingsDraft("已放弃改动");
        ShowSettingsFeedback("已放弃未保存的设置");
    }
}
