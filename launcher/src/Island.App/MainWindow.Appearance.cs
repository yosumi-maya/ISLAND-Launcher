using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Island.Core;

namespace Island.App;

public partial class MainWindow
{
    private bool updatingTheme, pickingThemeColor;
    private string previewThemeColor = AppearanceSettings.DefaultColor;
    private AppearanceEditor? appearanceEditor;
    private AppearancePreview? appearancePreview;
    private readonly Dictionary<Button, AppearancePreset> themeButtons = [];
    private static readonly (CardAnimationMode Mode, string Name)[] cardAnimations = [
        (CardAnimationMode.Off, "关"),
        (CardAnimationMode.FloatTilt, "悬浮跟随"),
        (CardAnimationMode.Lift, "轻盈上浮")
    ];
    private readonly DispatcherTimer appearanceTimer = new() { Interval = TimeSpan.FromMilliseconds(140) };
    private void InitializeAppearance(Func<string?>? backgroundPicker)
    {
        updatingTheme = true;
        foreach (var choice in AppearancePresets.All) AddAppearanceOption(choice);
        ThemeColorPalette.ColorSelected += color =>
        {
            pickingThemeColor = true;
            try { ThemeColorBox.Text = color; }
            finally { pickingThemeColor = false; }
        };
        HideSidebarDollBox.IsChecked = state.Appearance.HideSidebarDoll; DarkThemeBox.IsChecked = state.Appearance.DarkTheme;
        LaunchBarAlwaysBox.IsChecked = state.Appearance.LaunchBarMode == LaunchBarMode.Always;
        LaunchBarApproachBox.IsChecked = state.Appearance.LaunchBarMode == LaunchBarMode.OnApproach;
        foreach (var (mode, name) in cardAnimations)
        {
            var button = new RadioButton { Content = name, Tag = mode, GroupName = "CardAnimation", ToolTip = name,
                Style = (Style)FindResource("Filter"), Padding = new Thickness(10, 7, 10, 7), Margin = new Thickness(0, 0, 8, 6) };
            button.Checked += ChangeLibraryEffects; CardAnimationChoices.Children.Add(button);
        }
        SelectCardAnimation(state.Appearance.CardAnimation);
        LaunchBarHost.Attach(LibraryPage, LibraryPage.RowDefinitions[3]);
        appearanceEditor = new AppearanceEditor(state.Appearance, QueueAppearancePreview, backgroundPicker);
        BackgroundAppearanceHost.Content = appearanceEditor;
        appearancePreview = new AppearancePreview(SelectAppearanceArea); AppearancePreviewHost.Content = appearancePreview;
        CreateAppearanceRegionButtons();
        appearanceTimer.Tick += (_, _) => { appearanceTimer.Stop(); RefreshAppearancePreview(); };
        PreviewKeyDown += (_, e) =>
        {
            if (!AppearancePage.IsVisible || e.Key != Key.S || Keyboard.Modifiers != ModifierKeys.Control) return;
            SaveAppearance();
            e.Handled = true;
        };
        SourceInitialized += (_, _) => { ApplySavedAppearance(); RefreshAppearancePreview(); };
        Closed += (_, _) => appearanceTimer.Stop();
        updatingTheme = false;
        UpdateThemeButtons();
        LoadAppearanceDraft();
    }
    private void AddAppearanceOption(AppearancePreset choice)
    {
        var content = new StackPanel { Orientation = Orientation.Horizontal };
        var swatch = new SolidColorBrush((Color)ColorConverter.ConvertFromString(choice.Color));
        content.Children.Add(new Border { Width = 12, Height = 12, CornerRadius = new CornerRadius(6), Background = swatch, Margin = new Thickness(0, 0, 7, 0) });
        content.Children.Add(new TextBlock { Text = choice.Name });
        var button = new Button
        {
            Name = "ThemePresetButton", Content = content, Tag = choice.Color,
            ToolTip = choice.Name + " · 立即更改强调色",
            Padding = new Thickness(10, 7, 10, 7), Margin = new Thickness(0, 0, 7, 7)
        };
        AutomationProperties.SetName(button, choice.Name);
        button.Click += (_, _) => ApplyAppearancePreset(choice);
        themeButtons.Add(button, choice);
        ThemePresetButtons.Children.Add(button);
    }
    private void UpdateThemeButtons()
    {
        foreach (var (button, choice) in themeButtons)
        {
            var selected = string.Equals(choice.Color, state.ThemeColor, StringComparison.OrdinalIgnoreCase);
            button.BorderThickness = new Thickness(1);
            button.SetResourceReference(Control.BorderBrushProperty, selected ? "SelectionBorder" : "Line");
            button.SetResourceReference(Control.BackgroundProperty, selected ? "AccentSoft" : "Surface");
            AutomationProperties.SetItemStatus(button, selected ? "已应用" : "");
        }
        var color = ColorBrush(state.ThemeColor);
        SettingsAccentSample.Background = color;
        SettingsAccentLabel.Text = copyAccent is null ? $"当前强调色  {state.ThemeColor}" : $"副本临时色  {copyAccent} · 保存将修改共享设置";
        AppliedThemeColorSample.Background = color;
        AppliedThemeColorValue.Text = state.ThemeColor;
    }
    private static SolidColorBrush ColorBrush(string hex) => new((Color)ColorConverter.ConvertFromString(hex));

    private bool TryParseThemeColor(out string color)
    {
        color = ThemeColorBox.Text.Trim();
        if (!color.StartsWith('#')) color = "#" + color;
        try
        {
            color = AppearanceSettings.NormalizeColor(color);
            return true;
        }
        catch (ArgumentException) { return false; }
    }

    private void SetPreviewThemeColor(string color)
    {
        previewThemeColor = color;
        ThemeColorPalette.SetColor(color, true);
        ThemeColorSample.Background = ColorBrush(color);
        DraftThemeColorValue.Text = color;
    }

    private void PreviewThemeColor(object sender, TextChangedEventArgs e)
    {
        if (updatingTheme || appearanceEditor is null) return;
        var valid = TryParseThemeColor(out var color);
        UpdateThemeFieldFeedback(valid);
        if (valid) SetPreviewThemeColor(color);
        if (valid && pickingThemeColor)
        {
            UpdateAppearanceDraftStatus(TryReadAppearance(out var options), options);
            QueueAppearancePreview();
        }
        else RefreshAppearancePreview();
    }

    private void NormalizeThemeColorField(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (!updatingTheme && TryParseThemeColor(out var color) && ThemeColorBox.Text != color) ThemeColorBox.Text = color;
    }

    private void UpdateThemeFieldFeedback(bool valid)
    {
        var message = valid ? "输入 6 位 HEX 色值，或从下方选色。" : "请输入 6 位 HEX 色值，例如 #2D7568。";
        ThemeColorStatus.Text = message;
        ThemeColorStatus.SetResourceReference(TextBlock.ForegroundProperty, valid ? "Muted" : "DangerInk");
        ThemeColorBox.SetResourceReference(Control.BorderBrushProperty, valid ? "Line" : "DangerInk");
        AutomationProperties.SetHelpText(ThemeColorBox, message);
    }

    private void QueueAppearancePreview()
    {
        if (!updatingTheme && !appearanceTimer.IsEnabled) appearanceTimer.Start();
    }
    private void ApplySavedAppearance()
    {
        ThemeManager.Apply(DisplayAccent, dark: state.Appearance.DarkTheme);
        var result = WindowMaterials.Apply(this, state.Appearance);
        AppearanceRenderer.NativeWindow = result.Native;
        AppearanceRenderer.Apply(state.Appearance, DisplayAccent);
        WindowMaterials.ApplyCornerPreference(this);
        SidebarDoll.Visibility = state.Appearance.HideSidebarDoll ? Visibility.Collapsed : Visibility.Visible;
        LaunchBarHost.Apply(state.Appearance.LaunchBarMode);
        CardMotion.SetMode(InstanceList, state.Appearance.CardAnimation);
    }
    private void RefreshAppearancePreview()
    {
        var valid = TryReadAppearance(out var options);
        UpdateAppearanceDraftStatus(valid, options);
        if (!valid) return;

        if (appearancePreview is { } preview && (preview.RenderContext.Current != options || preview.RenderContext.ThemeColor != previewThemeColor))
            preview.Update(options, previewThemeColor);
        appearanceEditor?.RefreshThemeColor(appearancePreview?.Resources);
        var warning = "";
        foreach (var path in new[] { options.Window.ImagePath, options.Hero.ImagePath, options.RecentMap.ImagePath }.Where(path => path.Length > 0))
            try { BackgroundImages.Load(path); }
            catch (Exception ex) when (ex is IOException or ArgumentException or NotSupportedException or InvalidOperationException or FormatException or UnauthorizedAccessException) { warning = "背景图片不可用，预览使用主题底色。"; }
        appearanceEditor?.SetStatus(warning);
    }

    private void UpdateAppearanceDraftStatus(bool validSurfaces, LauncherAppearance options)
    {
        var validColor = TryParseThemeColor(out var color);
        var valid = validColor && validSurfaces;
        var dirty = !valid || color != state.ThemeColor || options != state.Appearance;
        SaveAppearanceButton.IsEnabled = valid && dirty;
        DiscardAppearanceButton.IsEnabled = dirty;
        SetAppearanceDraftStatus(!validColor ? "请修正主题色值" : !validSurfaces ? "请修正区域色值" : dirty ? "预览中 · 尚未保存" : "与已应用外观一致", !valid);
    }

    private void SetAppearanceDraftStatus(string text, bool error = false)
    {
        AppearanceDraftStatus.Text = text;
        AppearanceDraftStatus.SetResourceReference(TextBlock.ForegroundProperty, error ? "DangerInk" : "Muted");
    }

    private void SaveAppearance()
    {
        if (!TryParseThemeColor(out var color) || !TryReadAppearance(out var draft))
        {
            RefreshAppearancePreview();
            return;
        }
        if (color == state.ThemeColor && draft == state.Appearance) return;
        try
        {
            var appearance = BackgroundImages.Persist(draft, store.DirectoryPath);
            CommitAppearance(appearance, color); LoadAppearanceDraft();
            SetAppearanceDraftStatus("外观已保存并应用");
        }
        catch (Exception ex) { Report(ex); }
    }
    private void CommitAppearance(LauncherAppearance appearance, string color)
    {
        var previous = state.Appearance; var previousColor = state.ThemeColor;
        state.Appearance = appearance.Normalize(); state.ThemeColor = color;
        try { store.Save(state); }
        catch { state.Appearance = previous; state.ThemeColor = previousColor; throw; }
        appearanceTimer.Stop(); ApplySavedAppearance(); UpdateThemeButtons();
    }
    private void LoadAppearanceDraft()
    {
        appearanceTimer.Stop();
        updatingTheme = true;
        try
        {
            ThemeColorBox.Text = state.ThemeColor;
            SetPreviewThemeColor(state.ThemeColor);
            UpdateThemeFieldFeedback(true);
            HideSidebarDollBox.IsChecked = state.Appearance.HideSidebarDoll; DarkThemeBox.IsChecked = state.Appearance.DarkTheme;
            LaunchBarAlwaysBox.IsChecked = state.Appearance.LaunchBarMode == LaunchBarMode.Always;
            LaunchBarApproachBox.IsChecked = state.Appearance.LaunchBarMode == LaunchBarMode.OnApproach;
            SelectCardAnimation(state.Appearance.CardAnimation);
            appearanceEditor?.Load(state.Appearance);
        }
        finally { updatingTheme = false; }
        RefreshAppearancePreview();
    }
    private void ApplyAppearancePreset(AppearancePreset preset)
    {
        try
        {
            var draftFollowsLive = TryParseThemeColor(out var draftColor) && draftColor == state.ThemeColor;
            CommitAppearance(state.Appearance, preset.Color);
            if (draftFollowsLive)
            {
                updatingTheme = true;
                try { ThemeColorBox.Text = preset.Color; SetPreviewThemeColor(preset.Color); }
                finally { updatingTheme = false; }
            }
            RefreshAppearancePreview();
        }
        catch (Exception ex) { Report(ex); }
    }
    private bool SelectAppearanceArea(SurfaceArea area)
    {
        if (appearanceEditor?.SelectArea(area) != true) return false;
        ThemeSettingsSection.Visibility = area == SurfaceArea.Window ? Visibility.Visible : Visibility.Collapsed;
        foreach (var button in AppearanceRegionButtons.Children.OfType<Button>())
        {
            var selected = (SurfaceArea)button.Tag == area;
            button.SetResourceReference(Control.BackgroundProperty, selected ? "AccentSelection" : "Surface");
            button.SetResourceReference(Control.ForegroundProperty, selected ? "AccentSelectionInk" : "Ink");
            button.SetResourceReference(Control.BorderBrushProperty, selected ? "SelectionBorder" : "Line");
            AutomationProperties.SetItemStatus(button, selected ? "正在编辑" : "");
        }
        AppearanceSettingsScroll.ScrollToTop();
        return true;
    }

    private void CreateAppearanceRegionButtons()
    {
        var regions = new (SurfaceArea Area, string Label)[]
        {
            (SurfaceArea.Window, "主题与窗口"), (SurfaceArea.Sidebar, "侧栏"), (SurfaceArea.Content, "内容区"),
            (SurfaceArea.Hero, "上次游玩"), (SurfaceArea.RecentMap, "地图卡片"), (SurfaceArea.Instances, "实例卡片"),
            (SurfaceArea.LaunchBar, "启动栏"), (SurfaceArea.Panels, "设置与账号")
        };
        foreach (var (area, label) in regions)
        {
            var button = new Button { Content = label, Tag = area, ToolTip = AppearancePreview.AreaName(area),
                Padding = new Thickness(9, 4, 9, 4), MinHeight = 29, Margin = new Thickness(0, 0, 5, 3) };
            button.Click += (_, _) => { if (SelectAppearanceArea(area)) appearancePreview?.Highlight(area); };
            AppearanceRegionButtons.Children.Add(button);
        }
        SelectAppearanceArea(SurfaceArea.Window);
    }

    private void OpenAppearance(object sender, RoutedEventArgs e)
    {
        NavSettings.IsChecked = true;
        ShowPage(AppearancePage);
        if (SelectAppearanceArea(SurfaceArea.Window)) appearancePreview?.Highlight(SurfaceArea.Window);
        RefreshAppearancePreview();
    }
    private void EditRecentMapAppearance(object sender, RoutedEventArgs e)
    {
        OpenAppearance(sender, e);
        if (SelectAppearanceArea(SurfaceArea.RecentMap)) appearancePreview?.Highlight(SurfaceArea.RecentMap);
    }
    private void ReturnToSettings(object sender, RoutedEventArgs e)
    {
        NavSettings.IsChecked = true; ShowPage(SettingsWorkspace);
    }
    private void ScrollToThemeColor(object sender, RoutedEventArgs e)
    {
        if (!SelectAppearanceArea(SurfaceArea.Window)) return;
        appearancePreview?.Highlight(SurfaceArea.Window);
        ThemeColorBox.Focus(); ThemeColorBox.SelectAll();
    }
    private void DiscardAppearance(object sender, RoutedEventArgs e)
    {
        LoadAppearanceDraft();
        SetAppearanceDraftStatus("已恢复为当前外观");
    }
    private void SaveAppearanceClick(object sender, RoutedEventArgs e) => SaveAppearance();
    private bool TryReadAppearance(out LauncherAppearance appearance)
    {
        if (appearanceEditor is null) appearance = state.Appearance.Normalize();
        else if (!appearanceEditor.TryRead(out appearance)) return false;
        appearance.HideSidebarDoll = HideSidebarDollBox.IsChecked == true; appearance.DarkTheme = DarkThemeBox.IsChecked == true;
        appearance.LaunchBarMode = state.Appearance.LaunchBarMode;
        appearance.CardAnimation = state.Appearance.CardAnimation;
        return true;
    }
    private void SelectCardAnimation(CardAnimationMode mode)
    {
        if (!cardAnimations.Any(choice => choice.Mode == mode)) mode = CardAnimationMode.FloatTilt;
        foreach (var button in CardAnimationChoices.Children.OfType<RadioButton>()) button.IsChecked = (CardAnimationMode)button.Tag == mode;
    }
    private void ChangeLibraryEffects(object sender, RoutedEventArgs e)
    {
        if (updatingTheme || CardAnimationChoices is null || LaunchBarHost is null || !ready) return;
        try
        {
            var appearance = state.Appearance.Normalize();
            appearance.CardAnimation = CardAnimationChoices.Children.OfType<RadioButton>().Where(button => button.IsChecked == true)
                .Select(button => (CardAnimationMode)button.Tag).DefaultIfEmpty(state.Appearance.CardAnimation).First();
            appearance.LaunchBarMode = LaunchBarApproachBox.IsChecked == true ? LaunchBarMode.OnApproach : LaunchBarMode.Always;
            CommitAppearance(appearance, state.ThemeColor); RefreshAppearancePreview();
        }
        catch (Exception ex)
        {
            updatingTheme = true;
            SelectCardAnimation(state.Appearance.CardAnimation);
            LaunchBarAlwaysBox.IsChecked = state.Appearance.LaunchBarMode == LaunchBarMode.Always;
            LaunchBarApproachBox.IsChecked = state.Appearance.LaunchBarMode == LaunchBarMode.OnApproach;
            updatingTheme = false; Report(ex);
        }
    }
    private void ChangeDisplayOptions(object sender, RoutedEventArgs e)
    {
        if (SidebarDoll is null || HideSidebarDollBox is null || DarkThemeBox is null) return;
        if (!updatingTheme)
        {
            try
            {
                var appearance = state.Appearance.Normalize(); appearance.HideSidebarDoll = HideSidebarDollBox.IsChecked == true; appearance.DarkTheme = DarkThemeBox.IsChecked == true;
                CommitAppearance(appearance, state.ThemeColor); RefreshAppearancePreview();
            }
            catch (Exception ex)
            {
                updatingTheme = true; HideSidebarDollBox.IsChecked = state.Appearance.HideSidebarDoll; DarkThemeBox.IsChecked = state.Appearance.DarkTheme; updatingTheme = false;
                Report(ex);
            }
        }
    }
}
