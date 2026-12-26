using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Island.Core;
using Microsoft.Win32;

namespace Island.App;

public sealed class AppearanceEditor : StackPanel
{
    private readonly TextBlock title = new() { Name = "SelectedSurfaceTitle", FontSize = 17, FontWeight = FontWeights.SemiBold };
    private readonly List<RadioButton> materials = [];
    private readonly CheckBox followTheme = new() { Name = "FollowSurfaceTheme", Content = "跟随主题颜色", VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBox color = new() { Name = "SurfaceColorBox", ToolTip = "背景颜色 #RRGGBB", Width = 150 };
    private readonly CheckBox autoForeground = new() { Name = "AutoSurfaceForeground", Content = "文字自动适配背景", VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBox foreground = new() { Name = "SurfaceForegroundBox", ToolTip = "文字颜色 #RRGGBB", Width = 150 };
    private readonly TextBlock colorError = new(), foregroundError = new();
    private readonly StackPanel foregroundOptions = new() { Name = "SurfaceForegroundOptions", Margin = new Thickness(0, 12, 0, 0) };
    private readonly ColorPalette palette = new();
    private readonly Slider opacity = MakeSlider("SurfaceOpacity", 0, 100), blur = MakeSlider("SurfaceBlur", 0, 64), tint = MakeSlider("ImageTint", 0, 100), windowOpacity = MakeSlider("WindowOpacity", 40, 100);
    private readonly TextBlock opacityValue = new(), blurValue = new(), tintValue = new(), windowValue = new();
    private readonly StackPanel images = new(), wholeWindow = new(), materialBlur = new(), materialTint = new();
    private readonly TextBlock blurLabel, tintLabel;
    private readonly TextBlock imageName = new() { TextTrimming = TextTrimming.CharacterEllipsis, TextWrapping = TextWrapping.NoWrap, Margin = new Thickness(0, 0, 0, 8) };
    private readonly TextBlock status = new() { Name = "AppearanceStatus", Margin = new Thickness(0, 12, 0, 0) };
    private readonly Func<string?>? picker;
    private readonly Action changed;
    private LauncherAppearance draft;
    private SurfaceArea current;
    private bool loading;
    private string? validationError;
    private ResourceDictionary? previewTheme;
    public SurfaceArea SelectedArea => current;
    public AppearanceEditor(LauncherAppearance initial, Action onChanged, Func<string?>? imagePicker = null)
    {
        draft = initial.Normalize(); changed = onChanged; picker = imagePicker;
        System.Windows.Automation.AutomationProperties.SetName(color, "区域背景颜色");
        System.Windows.Automation.AutomationProperties.SetName(foreground, "地图卡片文字颜色");
        Children.Add(title);
        Hint("从左侧选择要编辑的区域。");
        Label(this, "材质");
        var choices = new WrapPanel();
        foreach (var (name, value) in new[] { ("纯色 / 图片", SurfaceMaterial.Solid), ("高斯模糊", SurfaceMaterial.Gaussian), ("液态玻璃", SurfaceMaterial.LiquidGlass) })
        {
            var option = new RadioButton { Content = name, Tag = value, GroupName = "SurfaceMaterials", Style = (Style)FindResource("Filter"), MinWidth = 98 };
            option.Checked += (_, _) => Change(); materials.Add(option); choices.Children.Add(option);
        }
        Children.Add(choices);
        Children.Add(wholeWindow);
        AddSlider(wholeWindow, "窗口透明度 · 整个启动器窗口", windowOpacity, windowValue);
        windowOpacity.Value = draft.WindowOpacity * 100; windowValue.Text = $"{windowOpacity.Value:0}%";
        AddSlider(this, "本区域底色不透明度", opacity, opacityValue);
        Children.Add(materialBlur); blurLabel = AddSlider(materialBlur, "模糊强度", blur, blurValue);
        Children.Add(materialTint); tintLabel = AddSlider(materialTint, "图片蒙层浓度", tint, tintValue);
        Label(this, "颜色");
        var colors = new DockPanel { Margin = new Thickness(0, 14, 0, 0) };
        DockPanel.SetDock(color, Dock.Right); colors.Children.Add(color); colors.Children.Add(followTheme); Children.Add(colors);
        AddColorError(this, colorError, "背景颜色需要 6 位 HEX 色值，例如 #2D7568。");
        Children.Add(palette);
        Label(foregroundOptions, "地图卡片文字");
        var textColors = new DockPanel(); DockPanel.SetDock(foreground, Dock.Right); textColors.Children.Add(foreground); textColors.Children.Add(autoForeground); foregroundOptions.Children.Add(textColors);
        AddColorError(foregroundOptions, foregroundError, "地图卡片文字颜色需要 6 位 HEX 色值，例如 #FFFFFF。");
        var textChoices = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
        AddButton(textChoices, "白色文字", (_, _) => SetForeground("#FFFFFF"));
        AddButton(textChoices, "深色文字", (_, _) => SetForeground("#22352E")); foregroundOptions.Children.Add(textChoices); Children.Add(foregroundOptions);
        palette.ColorSelected += selected =>
        {
            loading = true; followTheme.IsChecked = false; color.Text = selected; loading = false; Change();
        };
        Children.Add(images); Label(images, "背景图片"); images.Children.Add(imageName);
        var buttons = new WrapPanel(); AddButton(buttons, "选择背景图片", ChooseImage);
        AddButton(buttons, "使用纯色", (_, _) => { draft.For(current).ImagePath = ""; draft.For(current).DefaultIllustration = false; LoadSurface(); Notify(); });
        images.Children.Add(buttons);
        Label(this, "重置");
        var reset = new WrapPanel();
        AddButton(reset, "重置此区域", (_, _) => { draft.Set(current, new LauncherAppearance().For(current)); validationError = null; LoadSurface(); Notify(); });
        AddButton(reset, "重置全部背景与材质", (_, _) =>
        {
            if (!MessageWindow.Confirm(Window.GetWindow(this), "重置全部背景与材质", "将恢复所有区域的默认材质、底色与图片。保存外观设置后生效。", "重置全部")) return;
            draft = new LauncherAppearance { DarkTheme = draft.DarkTheme }; loading = true;
            windowOpacity.Value = 100; loading = false; validationError = null; LoadSurface(); Notify();
        });
        Children.Add(reset);
        status.Style = (Style)FindResource("Hint"); Children.Add(status);
        followTheme.Checked += (_, _) => Change(); followTheme.Unchecked += (_, _) => Change(); color.TextChanged += (_, _) => Change();
        autoForeground.Checked += (_, _) => Change(); autoForeground.Unchecked += (_, _) => Change(); foreground.TextChanged += (_, _) => Change();
        opacity.ValueChanged += (_, _) => Change(); blur.ValueChanged += (_, _) => Change(); tint.ValueChanged += (_, _) => Change();
        windowOpacity.ValueChanged += (_, _) => { windowValue.Text = $"{windowOpacity.Value:0}%"; UpdateLabels(); if (!loading) { draft.WindowOpacity = windowOpacity.Value / 100; Notify(); } };
        LoadSurface();
    }
    public bool SelectArea(SurfaceArea area)
    {
        if (!StoreSurface()) return false;
        current = area; LoadSurface(); return true;
    }
    internal bool TryRead(out LauncherAppearance appearance)
    {
        if (!StoreSurface()) { appearance = draft; return false; }
        appearance = draft.Normalize(); return true;
    }
    public void SetStatus(string description) { if (validationError is null) status.Text = description; }
    public void Load(LauncherAppearance appearance)
    {
        draft = appearance.Normalize(); validationError = null; loading = true; windowOpacity.Value = draft.WindowOpacity * 100; loading = false; LoadSurface();
    }
    private SurfaceMaterial Material => materials.FirstOrDefault(button => button.IsChecked == true)?.Tag is SurfaceMaterial value ? value : SurfaceMaterial.Solid;
    private void LoadSurface()
    {
        loading = true; title.Text = AppearancePreview.AreaName(current);
        var style = draft.For(current); foreach (var option in materials) option.IsChecked = (SurfaceMaterial)option.Tag == style.Material;
        followTheme.IsChecked = style.Color.Length == 0; color.Text = style.Color.Length == 0 ? ThemeSurfaceColor() : style.Color; color.IsEnabled = style.Color.Length > 0;
        palette.SetColor(color.Text, style.Color.Length > 0);
        autoForeground.IsChecked = style.ForegroundColor.Length == 0;
        foreground.Text = style.ForegroundColor.Length > 0 ? style.ForegroundColor : DefaultForeground(); foreground.IsEnabled = style.ForegroundColor.Length > 0;
        foregroundOptions.Visibility = current == SurfaceArea.RecentMap ? Visibility.Visible : Visibility.Collapsed;
        opacity.Value = style.Opacity * 100; blur.Value = style.BlurRadius; tint.Value = style.ImageTint * 100;
        wholeWindow.Visibility = current == SurfaceArea.Window ? Visibility.Visible : Visibility.Collapsed;
        images.Visibility = current is SurfaceArea.Window or SurfaceArea.Hero or SurfaceArea.RecentMap ? Visibility.Visible : Visibility.Collapsed;
        imageName.Text = style.ImagePath.Length == 0 ? current == SurfaceArea.Hero && style.DefaultIllustration ? "默认山林插画" : "未选择图片，使用主题底色" : Path.GetFileName(style.ImagePath);
        imageName.ToolTip = style.ImagePath; UpdateLabels(); loading = false;
        StoreSurface();
    }
    private bool StoreSurface()
    {
        if (loading) return true;
        var style = draft.For(current);
        var fillValid = ReadColor(color, followTheme.IsChecked != true, "背景颜色", out var fill);
        var textValid = ReadColor(foreground, current == SurfaceArea.RecentMap && autoForeground.IsChecked != true, "地图卡片文字颜色", out var text);
        colorError.Visibility = fillValid ? Visibility.Collapsed : Visibility.Visible;
        foregroundError.Visibility = textValid ? Visibility.Collapsed : Visibility.Visible;
        validationError = !fillValid ? colorError.Text : !textValid ? foregroundError.Text : null;
        if (validationError is not null) return false;
        if (current == SurfaceArea.RecentMap) style.ForegroundColor = text;
        style.Color = fill; style.Material = Material; style.Opacity = opacity.Value / 100; style.BlurRadius = blur.Value; style.ImageTint = tint.Value / 100;
        return true;
    }
    private static bool ReadColor(TextBox input, bool needed, string label, out string result)
    {
        result = "";
        var valid = true;
        if (needed)
        {
            var value = input.Text.Trim();
            if (!value.StartsWith('#')) value = "#" + value;
            try { result = AppearanceSettings.NormalizeColor(value); }
            catch (ArgumentException) { valid = false; }
        }
        input.SetResourceReference(Control.BorderBrushProperty, valid ? "Line" : "DangerInk");
        System.Windows.Automation.AutomationProperties.SetHelpText(input, valid ? label : label + "需要 6 位 HEX 色值");
        return valid;
    }
    private void Change()
    {
        if (loading) return;
        color.IsEnabled = followTheme.IsChecked != true; UpdateLabels();
        foreground.IsEnabled = autoForeground.IsChecked != true;
        if (StoreSurface())
        {
            if (followTheme.IsChecked == true) RefreshThemeColor(); else palette.SetColor(draft.For(current).Color, true);
        }
        Notify();
    }
    private string DefaultForeground()
    {
        var background = (Color)ColorConverter.ConvertFromString(color.Text.Length == 7 ? color.Text : "#243241");
        var candidate = ((previewTheme?["HeroText"] ?? TryFindResource("HeroText")) as SolidColorBrush)?.Color ?? Colors.White;
        var result = ThemeManager.Readable(candidate, background); return $"#{result.R:X2}{result.G:X2}{result.B:X2}";
    }
    private void SetForeground(string value)
    {
        loading = true; foreground.Text = value; autoForeground.IsChecked = false; loading = false; Change();
    }
    public void RefreshThemeColor(ResourceDictionary? theme = null)
    {
        if (theme is not null) previewTheme = theme;
        if (followTheme.IsChecked != true) return;
        var wasLoading = loading; loading = true;
        color.Text = ThemeSurfaceColor(); palette.SetColor(color.Text, false); loading = wasLoading;
    }
    private string ThemeSurfaceColor()
    {
        var resource = current switch { SurfaceArea.Window => "WindowBackground", SurfaceArea.Content => "ContentBackground", SurfaceArea.Hero => "HeroBackground", SurfaceArea.Sidebar => "SidebarBackground",
            SurfaceArea.RecentMap => "HeroSurface", _ => "Surface" };
        var rgb = ((previewTheme?[resource] ?? TryFindResource(resource)) as SolidColorBrush)?.Color ?? Colors.White;
        return $"#{rgb.R:X2}{rgb.G:X2}{rgb.B:X2}";
    }
    private void Notify() { if (!loading) changed(); }
    private void UpdateLabels()
    {
        opacityValue.Text = $"{opacity.Value:0}%"; blurValue.Text = $"{blur.Value:0}"; tintValue.Text = $"{tint.Value:0}%";
        var glass = Material == SurfaceMaterial.LiquidGlass;
        materialBlur.Visibility = glass || Material == SurfaceMaterial.Gaussian ? Visibility.Visible : Visibility.Collapsed;
        materialTint.Visibility = glass || draft.For(current).ImagePath.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        blurLabel.Text = glass ? "磨砂强度" : "模糊强度";
        tintLabel.Text = glass ? "玻璃蒙层浓度" : "图片蒙层浓度";
    }
    private void ChooseImage(object sender, RoutedEventArgs e)
    {
        if (!StoreSurface()) return;
        try
        {
            string? path;
            if (picker is not null) path = picker();
            else { var dialog = new OpenFileDialog { Title = "选择背景图片", Filter = "背景图片|*.png;*.jpg;*.jpeg;*.bmp" }; path = dialog.ShowDialog(Window.GetWindow(this)) == true ? dialog.FileName : null; }
            if (path is null) return;
            BackgroundImages.Load(path); draft.For(current).ImagePath = Path.GetFullPath(path); validationError = null; LoadSurface(); Notify();
        }
        catch (Exception ex) { validationError = ex.Message; status.Text = ex.Message; }
    }
    private static Slider MakeSlider(string name, double min, double max)
    {
        var slider = new Slider { Name = name, Minimum = min, Maximum = max, TickFrequency = 1, IsSnapToTickEnabled = true, MinHeight = 24, VerticalAlignment = VerticalAlignment.Center };
        slider.SetResourceReference(StyleProperty, "SettingsSlider");
        return slider;
    }
    private static void Label(Panel panel, string text) => panel.Children.Add(new TextBlock { Text = text, Margin = new Thickness(0, 10, 0, 8) });
    private void AddColorError(Panel panel, TextBlock field, string text)
    {
        field.Text = text;
        field.Style = (Style)FindResource("Hint");
        field.SetResourceReference(TextBlock.ForegroundProperty, "DangerInk");
        System.Windows.Automation.AutomationProperties.SetLiveSetting(field, System.Windows.Automation.AutomationLiveSetting.Polite);
        panel.Children.Add(field);
    }
    private void Hint(string text) => Children.Add(new TextBlock { Text = text, Style = (Style)FindResource("Hint"), Margin = new Thickness(0, 6, 0, 4) });
    private static TextBlock AddSlider(Panel panel, string text, Slider slider, TextBlock value)
    {
        var label = new TextBlock { Text = text, Margin = new Thickness(0, 10, 0, 8) }; panel.Children.Add(label);
        System.Windows.Automation.AutomationProperties.SetLabeledBy(slider, label);
        var grid = new Grid(); grid.ColumnDefinitions.Add(new ColumnDefinition()); grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(58) });
        grid.Children.Add(slider); Grid.SetColumn(value, 1); value.HorizontalAlignment = HorizontalAlignment.Right; value.VerticalAlignment = VerticalAlignment.Center; grid.Children.Add(value); panel.Children.Add(grid);
        return label;
    }
    private Button AddButton(Panel panel, string text, RoutedEventHandler action)
    {
        var button = new Button { Content = text, Padding = new Thickness(12, 8, 12, 8), Margin = new Thickness(0, 0, 8, 6) }; button.Click += action; panel.Children.Add(button);
        return button;
    }
}
