using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using BlockDock.Core;
using Island.Core;
using Microsoft.Win32;

namespace Island.App;

public sealed class InstancePage : FormPage
{
    private readonly InstanceCard card;
    private readonly CancellationTokenSource lifetime = new();
    private readonly ComboBox java = new() { Name = "InstanceJavaBox", IsEditable = true, IsTextSearchEnabled = false, DisplayMemberPath = "Display", MinWidth = 160 };
    private readonly TextBlock javaStatus = new() { Name = "InstanceJavaStatus", Text = "可沿用全局设置、自动匹配，或为这个版本单独选择 Java。", TextWrapping = TextWrapping.Wrap, FontSize = 11, Margin = new Thickness(0, 7, 0, 0) };
    private readonly TextBlock modSummary = new() { Margin = new Thickness(0, 0, 0, 10) };
    private readonly TextBlock status = new() { VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock modMetric = new();
    private bool hasChanges;
    private readonly WorldBrowser worlds;
    private (Button Button, TextBlock Dot, string Title, string Hint, StackPanel Body)[] sections = [];
    internal int SelectedSection { get; private set; }
    private TextBlock sectionTitle = null!, sectionHint = null!, sectionMode = null!, sidebarName = null!;
    private Border sectionBadge = null!;
    private ScrollViewer sectionScroll = null!;
    public InstancePage(Window owner, InstanceCard instance, LauncherState state, Action save, Action openMods, Func<bool>? delete = null) : base(owner, instance.DisplayName, instance.VersionLine + " · " + instance.Loader + $" · 累计游玩 {instance.Preferences.PlayedMinutes:0.0} 分钟\n" + instance.Runtime.Reason + "\n" + instance.RuntimeDirectory, "实例管理")
    {
        card = instance;
        var runtimes = owner is MainWindow main ? main.JavaRuntimes : new JavaRuntimeCache();
        var effective = state.RuntimeFor(card.GameDirectory, card.Id);
        Closed += (_, _) => lifetime.Cancel();
        var runtimePage = new StackPanel();
        var modsPage = new StackPanel();
        var foldersPage = new StackPanel();
        var dangerPage = new StackPanel();
        var folders = new UniformGrid { Columns = 2 };
        foldersPage.Children.Add(folders);
        foreach (var (label, relative) in new[] { ("游戏目录", ""), ("存档", "saves"), ("资源包", "resourcepacks"), ("光影", "shaderpacks") })
        {
            var path = relative.Length == 0 ? card.RuntimeDirectory : SafePaths.Under(card.RuntimeDirectory, relative);
            var folder = new StackPanel();
            folder.Children.Add(new TextBlock { Text = label, FontWeight = FontWeights.SemiBold });
            folder.Children.Add(new TextBlock { Text = path, ToolTip = path, Style = (Style)FindResource("Hint"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 8) });
            var buttons = new WrapPanel();
            buttons.Children.Add(Button("打开 ↗", (_, _) => Try(() => { Directory.CreateDirectory(path); MainWindow.OpenPath(path); })));
            buttons.Children.Add(Button("复制路径", (_, _) => Try(() => { Clipboard.SetText(path); Feedback("已复制路径", toast: true); })));
            folder.Children.Add(buttons);
            folders.Children.Add(new Border { Style = (Style)FindResource("Card"), Child = folder, Margin = new Thickness(0, 0, 10, 10), Padding = new Thickness(14) });
        }
        foldersPage.Children.Add(new TextBlock { Text = "打开前会自动创建缺失的文件夹。", Style = (Style)FindResource("Hint") });
        var dangerContent = new StackPanel();
        var dangerTitle = new TextBlock { Text = "删除实例", FontSize = 17, FontWeight = FontWeights.SemiBold };
        dangerTitle.SetResourceReference(TextBlock.ForegroundProperty, "DangerInk");
        dangerContent.Children.Add(dangerTitle);
        dangerContent.Children.Add(new TextBlock { Text = "版本目录及其中的文件会移至回收站。请先结束游戏和当前任务，并完成或取消下载。",
            Style = (Style)FindResource("Hint"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 12) });
        var dangerCard = new Border { Style = (Style)FindResource("Card"), Child = dangerContent, Padding = new Thickness(16) };
        dangerCard.SetResourceReference(Border.BorderBrushProperty, "DangerInk");
        dangerPage.Children.Add(dangerCard);

        var favorite = new CheckBox { Name = "FavoriteBox", Content = "☆ 收藏", IsChecked = card.Preferences.Favorite, VerticalAlignment = VerticalAlignment.Center,
            Style = (Style)FindResource("InstanceFavorite"), Margin = new Thickness(12, 0, 0, 0) };
        var heroIcon = new Image { Source = card.Icon, Width = 52, Height = 52, Margin = new Thickness(0, 0, 14, 0) };
        RenderOptions.SetBitmapScalingMode(heroIcon, BitmapScalingMode.NearestNeighbor);
        var displayName = new TextBlock { Text = card.DisplayName, FontSize = 19, FontWeight = FontWeights.SemiBold,
            TextWrapping = TextWrapping.NoWrap, TextTrimming = TextTrimming.CharacterEllipsis };
        var tags = new WrapPanel { Margin = new Thickness(0, 6, 0, 0) };
        foreach (var tag in new[] { card.VersionLine, card.Loader, card.Runtime.Isolated ? "独立目录" : "共享目录" })
            tags.Children.Add(new Border { Style = (Style)FindResource("Card"), Padding = new Thickness(8, 2, 8, 2),
                Margin = new Thickness(0, 0, 6, 0), Child = new TextBlock { Text = tag, FontSize = 11 } });
        var identity = new StackPanel(); identity.Children.Add(displayName); identity.Children.Add(tags);
        var overview = new DockPanel();
        DockPanel.SetDock(favorite, Dock.Right); overview.Children.Add(favorite);
        overview.Children.Add(heroIcon); overview.Children.Add(identity); Body.Children.Add(overview);
        var facts = new UniformGrid { Columns = 3, Margin = new Thickness(0, 14, 0, 4) };
        facts.Children.Add(Fact("累计游玩", new TextBlock { Text = $"{card.Preferences.PlayedMinutes:0.0} 分钟" }));
        facts.Children.Add(Fact("上次游玩", new TextBlock { Text = card.Preferences.LastPlayed?.ToLocalTime().ToString("MM.dd HH:mm") ?? "尚未游玩" }));
        facts.Children.Add(Fact("模组", modMetric));
        Body.Children.Add(facts);
        Label("基本设置");
        var iconKey = card.Preferences.IconKey; var iconPng = card.Preferences.IconPng;
        var iconPreview = new Image { Name = "InstanceIconPreview", Source = card.Icon, Width=32,Height=32,Stretch=Stretch.Uniform,Margin=new Thickness(12,0,12,0) };
        RenderOptions.SetBitmapScalingMode(iconPreview, BitmapScalingMode.NearestNeighbor);
        Action refreshDraft = () => { };
        void UpdateIcon()
        {
            iconPreview.Source = heroIcon.Source = iconPng is not null ? InstanceIcons.Decode(iconPng)
                : InstanceIcons.Contains(iconKey) ? InstanceIcons.Builtin(iconKey) : new InstanceCard(card.Instance, new InstancePreferences()).Icon;
        }

        var iconRow=new Grid { Margin=new Thickness(16,10,10,10),MinHeight=36 };
        iconRow.ColumnDefinitions.Add(new ColumnDefinition());
        for(var column=0;column<3;column++) iconRow.ColumnDefinitions.Add(new ColumnDefinition { Width=GridLength.Auto });
        iconRow.Children.Add(new TextBlock { Text="游戏图标",VerticalAlignment=VerticalAlignment.Center }); Grid.SetColumn(iconPreview,1); iconRow.Children.Add(iconPreview);
        var editIcon=Button("\uE70F",(_,_) => Try(() =>
        {
            var chooser=new InstanceIconWindow(HostWindow,iconKey,iconPng);
            if(chooser.ShowDialog()!=true) return;
            iconKey=chooser.IconKey; iconPng=chooser.IconPng;
            UpdateIcon();
            refreshDraft();
        }));
        editIcon.Name="EditInstanceIconButton"; editIcon.FontFamily=new FontFamily("Segoe MDL2 Assets"); editIcon.ToolTip="更换游戏图标";
        System.Windows.Automation.AutomationProperties.SetName(editIcon,"更换游戏图标"); Grid.SetColumn(editIcon,2); iconRow.Children.Add(editIcon);
        var resetIcon=Button("\uE777",(_,_) =>
        {
            iconKey=""; iconPng=null;
            UpdateIcon(); refreshDraft();
        });
        resetIcon.Name="ResetInstanceIconButton"; resetIcon.FontFamily=new FontFamily("Segoe MDL2 Assets"); resetIcon.ToolTip="恢复默认图标";
        System.Windows.Automation.AutomationProperties.SetName(resetIcon,"恢复默认图标"); Grid.SetColumn(resetIcon,3); iconRow.Children.Add(resetIcon);
        var iconSurface=new Border { Child=iconRow,CornerRadius=new CornerRadius(9),BorderThickness=new Thickness(1),Margin=new Thickness(0,0,0,8) };
        iconSurface.SetResourceReference(Border.BackgroundProperty,"Surface"); iconSurface.SetResourceReference(Border.BorderBrushProperty,"Line"); Body.Children.Add(iconSurface);
        var fields = new Grid { Margin = new Thickness(0, 8, 0, 0) };
        fields.ColumnDefinitions.Add(new ColumnDefinition());
        var left = new StackPanel();
        left.Children.Add(new TextBlock { Text = "显示名称（不改变目录名）", Margin = new Thickness(0, 0, 0, 8) });
        var name = new TextBox { Name = "InstanceDisplayName", Text = card.DisplayName }; left.Children.Add(name); fields.Children.Add(left);
        left.Children.Add(new TextBlock { Text = "1–100 个字符，仅用于界面显示。", Style = (Style)FindResource("Hint"), Margin = new Thickness(0, 6, 0, 0) });
        Body.Children.Add(fields);
        Label("运行目录");
        Body.Children.Add(new TextBlock { Text = card.Runtime.Reason, Style = (Style)FindResource("Hint") });
        var runtimePath = new DockPanel();
        var copy = Button("复制路径", (_, _) => Try(() => { Clipboard.SetText(card.RuntimeDirectory); Feedback("已复制路径", toast: true); }));
        copy.Padding = new Thickness(12, 4, 12, 4);
        copy.VerticalAlignment = VerticalAlignment.Center;
        DockPanel.SetDock(copy, Dock.Right); runtimePath.Children.Add(copy);
        runtimePath.Children.Add(new TextBlock { Text = card.RuntimeDirectory, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center, ToolTip = card.RuntimeDirectory });
        Body.Children.Add(new Border { Style = (Style)FindResource("Card"), Child = runtimePath, Padding = new Thickness(10, 5, 8, 5) });
        const string independentLabel = "使用独立运行设置";
        const string independentHelp = "关闭时沿用全局设置（Java、内存与 JVM 参数），开启后下面三项可单独调整。";
        var independentCaption = new StackPanel();
        var independentTitle = new TextBlock { Text = independentLabel };
        independentTitle.SetResourceReference(TextBlock.ForegroundProperty, "Ink");
        var independentDescription = new TextBlock { Text = independentHelp, FontSize = 11, Margin = new Thickness(0, 3, 0, 0) };
        independentDescription.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        independentCaption.Children.Add(independentTitle);
        independentCaption.Children.Add(independentDescription);
        var independent = new CheckBox
        {
            Name = "IndependentRuntimeBox", Content = independentCaption, IsChecked = card.Preferences.HasIndependentSettings,
            Margin = new Thickness(0, 4, 0, 8), VerticalContentAlignment = VerticalAlignment.Top
        };
        System.Windows.Automation.AutomationProperties.SetName(independent, independentLabel);
        System.Windows.Automation.AutomationProperties.SetHelpText(independent, independentHelp);
        runtimePage.Children.Add(independent);
        var inheritButton = Button("改为独立设置", (_, _) => { independent.Focus(); independent.IsChecked = true; });
        inheritButton.Padding = new Thickness(11, 6, 11, 6);
        inheritButton.FontSize = 12;
        var inheritRow = new WrapPanel { Name = "RuntimeInheritanceHint", Margin = new Thickness(0, 8, 0, 12) };
        inheritRow.Children.Add(new TextBlock { Text = "当前沿用全局设置，三项已锁定。", Style = (Style)FindResource("Hint"), VerticalAlignment = VerticalAlignment.Center });
        inheritRow.Children.Add(inheritButton); runtimePage.Children.Add(inheritRow);
        var javaEditor = new StackPanel();
        var javaSetting = new InstanceSettingRow("游戏 Java", javaEditor, "可沿用全局设置、自动匹配，或为这个版本单独选择 Java")
        { Name = "InstanceJavaSetting", Margin = new Thickness(0, 0, 0, 8) };
        runtimePage.Children.Add(javaSetting);
        var javaRow = new Grid(); javaRow.ColumnDefinitions.Add(new ColumnDefinition());
        javaRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto }); javaRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var choices = new[] { new JavaChoice(null, "沿用全局设置"), new JavaChoice("", "自动选择（按此版本要求）") };
        object?[] savedRuntime = [];
        void SetJavaChoices(IReadOnlyList<JavaInstallation> found, string? value)
        {
            var all = choices.Concat(found.Select(runtime => new JavaChoice(runtime.Path, runtime.Display))).ToArray(); java.ItemsSource = all;
            java.SelectedItem = all.FirstOrDefault(choice => string.Equals(choice.Path, value, StringComparison.OrdinalIgnoreCase));
            if (java.SelectedItem is null) java.Text = value ?? "";
        }
        SetJavaChoices(runtimes.Snapshot().Items, card.Preferences.JavaPath);
        java.ToolTip = "全局 Java：" + (string.IsNullOrWhiteSpace(state.JavaPath) ? "自动选择" : state.JavaPath); javaRow.Children.Add(java);
        var browseJava = Button("浏览…", (_, _) =>
        {
            var file = new OpenFileDialog { Title = "为此版本选择 Java", Filter = "Java 程序|java.exe;javaw.exe" };
            if (file.ShowDialog(HostWindow) == true) { java.SelectedItem = null; java.Text = file.FileName; }
        }); Grid.SetColumn(browseJava, 1); javaRow.Children.Add(browseJava);
        var detectingJava = false;
        async Task RefreshJava(bool force, Button button)
        {
            if (detectingJava) return;
            detectingJava = true;
            button.IsEnabled = false; javaStatus.Text = "正在载入 Java 检测记录…";
            var saved = card.Preferences.JavaPath;
            var missingSelection = !string.IsNullOrWhiteSpace(saved) && !File.Exists(saved);
            var snapshot = runtimes.Snapshot();
            var missing = missingSelection ? saved : snapshot.MissingPaths.FirstOrDefault();
            if (missing is not null) javaStatus.Text = "未找到该路径的 Java：" + missing + "\n正在自动重新检测…";
            try
            {
                var value = ReadJava();
                var found = await runtimes.GetAvailableAsync(card.GameDirectory, value ?? state.JavaPath, lifetime.Token, force || missingSelection);
                lifetime.Token.ThrowIfCancellationRequested(); value = ReadJava();
                if (force) card.Preferences.AutoSelectedJavaPath = "";
                if (missingSelection && card.Preferences.JavaPath == saved)
                {
                    card.Preferences.JavaPath = "";
                    try { save(); } catch { card.Preferences.JavaPath = saved; throw; }
                    if (string.Equals(value, saved, StringComparison.OrdinalIgnoreCase)) value = "";
                    if (savedRuntime.Length > 1) savedRuntime[1] = "";
                }
                else if (force) save();
                SetJavaChoices(found, value);
                javaStatus.Text = (missing is null ? "" : "未找到该路径的 Java：" + missing + "\n已自动重新检测。" + (missingSelection ? "此实例已改为自动选择。" : "") + "\n")
                    + (found.Count == 0 ? "未检测到 Java。请安装 64 位 Java 后重新检测，或手动选择 java.exe。" : $"已载入 {found.Count} 个 Java 环境。启动时会校验此版本要求的 Java 版本和位数。")
                    + (runtimes.SaveWarning is null ? "" : "\n" + runtimes.SaveWarning);
            }
            catch (OperationCanceledException) { }
            catch (Exception ex) { javaStatus.Text = ex.Message; }
            finally { detectingJava = false; button.IsEnabled = true; }
        }
        var detectJava = Button("检测", async (sender, _) => await RefreshJava(true, (Button)sender));
        Loaded += async (_, _) => await RefreshJava(false, detectJava);
        Grid.SetColumn(detectJava, 2); javaRow.Children.Add(detectJava);
        javaEditor.Children.Add(javaRow); javaEditor.Children.Add(javaStatus);
        var memory = new MemoryAllocationEditor { Name = "InstanceMemoryEditor" };
        memory.Load(effective.AutoMemory, effective.MemoryMb, card.RuntimeDirectory);
        var memorySetting = new InstanceSettingRow("游戏内存", memory, "自动分配或手动指定上限")
        { Name = "InstanceMemorySetting", Margin = new Thickness(0, 0, 0, 8) };
        runtimePage.Children.Add(memorySetting);
        var jvmEditor = new JvmSettingsEditor(); jvmEditor.Load(effective.Jvm);
        var advancedSetting = new InstanceSettingRow("高级选项", jvmEditor, "虚拟机与游戏参数、启动前命令、兼容性与显卡设置") { Name = "InstanceAdvancedSetting" };
        runtimePage.Children.Add(advancedSetting);
        void UpdateSummaries()
        {
            var inherited = independent.IsChecked != true;
            var path = inherited ? state.JavaPath : ReadJava();
            var followsGlobal = path is null || (inherited && path.Length == 0);
            var javaSummary = followsGlobal ? "沿用全局设置" : string.IsNullOrEmpty(path) ? "自动选择 Java" : path;
            javaSetting.Summary = (inherited ? "全局 · " : "") + javaSummary;
            memorySetting.Summary = (inherited ? "全局 · " : "") + ((inherited ? state.AutoMemory : memory.Automatic) ? "自动分配内存" : $"{(inherited ? state.MemoryMb : memory.ManualMemoryMb) / 1024d:0.0} GB");
            advancedSetting.Summary = (inherited ? "全局 · " : "") + "按需调整";
        }
        java.SelectionChanged += (_, _) => UpdateSummaries();
        java.AddHandler(TextBox.TextChangedEvent, new TextChangedEventHandler((_, _) => UpdateSummaries()));
        memory.AutomaticOption.Checked += (_, _) => UpdateSummaries(); memory.CustomOption.Checked += (_, _) => UpdateSummaries();
        memory.MemorySlider.ValueChanged += (_, _) => UpdateSummaries();
        void UpdateRuntimeControls()
        {
            var enabled = independent.IsChecked == true;
            javaSetting.IsEnabled = memorySetting.IsEnabled = advancedSetting.IsEnabled = enabled;
            inheritRow.Visibility = enabled ? Visibility.Collapsed : Visibility.Visible;
            UpdateSummaries();
        }
        ControlMotion.SetReveal(inheritRow, true);
        independent.Checked += (_, _) => UpdateRuntimeControls(); independent.Unchecked += (_, _) => UpdateRuntimeControls();
        UpdateRuntimeControls();
        if (!card.Runtime.Isolated) modsPage.Children.Add(new TextBlock { Text = "当前模组保存在共享根目录，修改会影响使用同一目录的版本。", Style = (Style)FindResource("Hint") });
        modsPage.Children.Add(modSummary);
        var manageMods = Button("管理模组", (_, _) => Try(openMods));
        manageMods.HorizontalAlignment = HorizontalAlignment.Left; manageMods.Margin = new Thickness(0); modsPage.Children.Add(manageMods);
        object?[] IdentityFields() => [name.Text.Trim(), favorite.IsChecked, iconKey, iconPng];
        object?[] RuntimeFields() => independent.IsChecked == true
            ? new object?[] { true, ReadJava(), memory.Automatic, memory.ManualMemoryMb }.Concat(jvmEditor.DraftFields()).ToArray()
            : [false];
        var savedIdentity = IdentityFields();
        savedRuntime = RuntimeFields();
        var discard = new Button { Content = "放弃改动" };
        var saveButton = new Button { Content = "保存设置", Style = (Style)FindResource("Primary"), Margin = new Thickness(8, 0, 0, 0) };
        discard.Click += (_, _) => Discard();
        saveButton.Click += (_, _) => Save();
        discard.Tag = "Esc"; saveButton.Tag = "Ctrl+S";
        discard.ContentTemplate = saveButton.ContentTemplate = (DataTemplate)FindResource("SettingsActionContent");
        discard.ToolTip = "放弃改动 (Esc)"; saveButton.ToolTip = "保存设置 (Ctrl+S)";
        Actions.Children.Add(discard); Actions.Children.Add(saveButton);

        void UpdateDraft()
        {
            static int Changes(object?[] fields, object?[] previous) =>
                Math.Abs(fields.Length - previous.Length) + fields.Zip(previous).Count(pair => !Equals(pair.First, pair.Second));
            var identityChanges = Changes(IdentityFields(), savedIdentity);
            var runtime = RuntimeFields();
            var runtimeChanges = runtime.Length == savedRuntime.Length ? Changes(runtime, savedRuntime) : 1;
            var count = identityChanges + runtimeChanges;
            hasChanges = count > 0;
            sections[0].Dot.Visibility = identityChanges > 0 ? Visibility.Visible : Visibility.Collapsed;
            sections[1].Dot.Visibility = runtimeChanges > 0 ? Visibility.Visible : Visibility.Collapsed;
            discard.IsEnabled = saveButton.IsEnabled = hasChanges;
            displayName.Text = name.Text.Trim().Length == 0 ? card.DisplayName : name.Text.Trim();
            favorite.Content = favorite.IsChecked == true ? "★ 已收藏" : "☆ 收藏";
            Feedback(count == 0 ? "当前没有未保存的改动" : $"{count} 项未保存的改动");
        }

        void Discard()
        {
            var saved = card.Preferences;
            name.Text = card.DisplayName; iconKey = saved.IconKey; iconPng = saved.IconPng; UpdateIcon();
            favorite.IsChecked = saved.Favorite; independent.IsChecked = saved.HasIndependentSettings;
            var configured = state.RuntimeFor(card.GameDirectory, card.Id);
            SetJavaChoices(runtimes.Snapshot().Items, saved.JavaPath);
            memory.Load(configured.AutoMemory, configured.MemoryMb, card.RuntimeDirectory);
            jvmEditor.Load(configured.Jvm);
            savedIdentity = IdentityFields(); savedRuntime = RuntimeFields();
            UpdateDraft(); Feedback("已放弃改动", toast: true);
        }

        void Save() => Try(() =>
        {
            var display = name.Text.Trim(); if (display.Length is 0 or > 100) throw new ArgumentException("显示名称需为 1–100 个字符。");
            int? value = null; string? javaPath = null; JvmSettings? jvm = null; bool? automatic = null;
            if (independent.IsChecked == true)
            {
                value = memory.ManualMemoryMb;
                javaPath = ReadJava(); automatic = memory.Automatic; jvm = jvmEditor.Read();
                if (!string.IsNullOrEmpty(javaPath) && !File.Exists(javaPath)) throw new ArgumentException("Java 路径不存在。请重新选择，或选择自动匹配 / 沿用全局设置。");
                if (automatic != true && jvm.InitialMemoryMb > value) throw new ArgumentException("初始堆内存不能大于最大游戏内存。");
            }
            var prefs = card.Preferences;
            var previous = (prefs.IconKey, prefs.IconPng, prefs.DisplayName, prefs.Favorite, prefs.MemoryMb, prefs.JavaPath, prefs.AutoMemory, prefs.Jvm);
            if (name.Text.Trim() != card.DisplayName || prefs.DisplayName.Length > 0) prefs.DisplayName = display;
            prefs.IconKey = iconKey; prefs.IconPng = iconPng; prefs.Favorite = favorite.IsChecked == true;
            prefs.MemoryMb = value; prefs.JavaPath = javaPath; prefs.AutoMemory = automatic; prefs.Jvm = jvm;
            try { save(); }
            catch
            {
                (prefs.IconKey, prefs.IconPng, prefs.DisplayName, prefs.Favorite, prefs.MemoryMb, prefs.JavaPath, prefs.AutoMemory, prefs.Jvm) = previous;
                throw;
            }
            savedIdentity = IdentityFields(); savedRuntime = RuntimeFields(); UpdateDraft();
            sidebarName.Text = card.DisplayName;
            Feedback("实例设置已保存", toast: true);
        });

        if (delete is not null)
        {
            var remove = Button("删除实例", (_, _) => Try(() =>
            {
                if (!delete()) return;
                hasChanges = false; Close();
                if (HostWindow is MainWindow mainWindow) mainWindow.ShowSettingsFeedback("已删除实例：" + card.DisplayName);
            }));
            remove.Margin = new Thickness(0);
            remove.SetResourceReference(Control.ForegroundProperty, "DangerInk");
            remove.SetResourceReference(Control.BorderBrushProperty, "DangerInk");
            remove.HorizontalAlignment = HorizontalAlignment.Left;
            dangerContent.Children.Add(remove);
        }
        worlds = new WorldBrowser(card, save, state.Accounts.FirstOrDefault(a => a.Id == state.SelectedAccountId)?.Uuid, lifetime.Token);
        var savesPage = new StackPanel(); savesPage.Children.Add(worlds);
        SetupSections(heroIcon, Body, runtimePage, modsPage, savesPage, foldersPage, dangerPage);
        refreshDraft = UpdateDraft;
        AddHandler(TextBox.TextChangedEvent, new TextChangedEventHandler((_, _) => UpdateDraft()));
        AddHandler(Selector.SelectionChangedEvent, new SelectionChangedEventHandler((_, _) => UpdateDraft()));
        AddHandler(ToggleButton.CheckedEvent, new RoutedEventHandler((_, _) => UpdateDraft()));
        AddHandler(ToggleButton.UncheckedEvent, new RoutedEventHandler((_, _) => UpdateDraft()));
        AddHandler(Slider.ValueChangedEvent, new RoutedPropertyChangedEventHandler<double>((_, _) => UpdateDraft()));
        PreviewKeyDown += (_, e) =>
        {
            if (!hasChanges) return;
            if (e.Key == Key.S && Keyboard.Modifiers == ModifierKeys.Control) { Save(); e.Handled = true; }
            else if (e.Key == Key.Escape) { Discard(); e.Handled = true; }
        };
        UpdateDraft();
        ReloadMods();
    }

    private Border Fact(string title, TextBlock value)
    {
        var body = new StackPanel();
        body.Children.Add(new TextBlock { Text = title, Style = (Style)FindResource("Hint") });
        value.FontWeight = FontWeights.SemiBold; body.Children.Add(value);
        return new Border { Style = (Style)FindResource("Card"), Padding = new Thickness(12, 8, 12, 8), Margin = new Thickness(0, 0, 8, 0), Child = body };
    }

    private void SetupSections(Image heroIcon, params StackPanel[] panels)
    {
        var layout = new Grid();
        layout.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(176) });
        layout.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(20) });
        layout.ColumnDefinitions.Add(new ColumnDefinition());
        var sidebar = new DockPanel();
        var nav = new StackPanel();
        var navHint = new TextBlock { Text = "改动会显示圆点，\n保存后生效。", Style = (Style)FindResource("Hint"), FontSize = 11, LineHeight = 18, Margin = new Thickness(10, 0, 0, 10) };
        DockPanel.SetDock(navHint, Dock.Bottom); sidebar.Children.Add(navHint); sidebar.Children.Add(nav);
        if (BackButton.Parent is Panel previous) previous.Children.Remove(BackButton);
        BackButton.Padding = new Thickness(6, 8, 10, 8); BackButton.Margin = new Thickness(0, 0, 0, 10);
        nav.Children.Add(BackButton);
        var identity = new DockPanel { Margin = new Thickness(10, 2, 8, 14) };
        var thumbnail = new Image { Width = 30, Height = 30 };
        thumbnail.SetBinding(Image.SourceProperty, new Binding(nameof(Image.Source)) { Source = heroIcon });
        RenderOptions.SetBitmapScalingMode(thumbnail, BitmapScalingMode.NearestNeighbor);
        var tile = new Border { Child = thumbnail, Width = 40, Height = 40, CornerRadius = new CornerRadius(9),
            BorderThickness = new Thickness(1), Margin = new Thickness(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center };
        tile.SetResourceReference(Border.BackgroundProperty, "SelectionBackground");
        tile.SetResourceReference(Border.BorderBrushProperty, "Line");
        DockPanel.SetDock(tile, Dock.Left);
        identity.Children.Add(tile);
        var metadata = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        sidebarName = new TextBlock { Text = card.DisplayName, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap,
            TextTrimming = TextTrimming.CharacterEllipsis, LineHeight = 17, MaxHeight = 34 };
        sidebarName.SetBinding(ToolTipProperty, new Binding(nameof(TextBlock.Text)) { Source = sidebarName });
        metadata.Children.Add(sidebarName);
        metadata.Children.Add(new TextBlock { Text = card.VersionLine + " · " + card.Loader, Style = (Style)FindResource("Hint"),
            FontSize = 11, LineHeight = 16, MaxHeight = 32, TextWrapping = TextWrapping.Wrap,
            TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 2, 0, 0) });
        identity.Children.Add(metadata); nav.Children.Add(identity);
        nav.Children.Add(new TextBlock { Text = "实例管理", Style = (Style)FindResource("Hint"), FontSize = 11, FontWeight = FontWeights.SemiBold, Margin = new Thickness(10, 0, 0, 8) });
        layout.Children.Add(sidebar);
        var workspace = new Grid();
        workspace.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        workspace.RowDefinitions.Add(new RowDefinition());
        workspace.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        Grid.SetColumn(workspace, 2); layout.Children.Add(workspace);
        var header = new DockPanel { Margin = new Thickness(0, 0, 0, 14) };
        sectionMode = new TextBlock { FontSize = 11, FontWeight = FontWeights.SemiBold };
        sectionBadge = new Border { Child = sectionMode, CornerRadius = new CornerRadius(10), Padding = new Thickness(9, 2, 9, 2),
            VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 5, 0) };
        DockPanel.SetDock(sectionBadge, Dock.Right); header.Children.Add(sectionBadge);
        var headings = new StackPanel();
        sectionTitle = new TextBlock { FontSize = 22, FontWeight = FontWeights.SemiBold };
        sectionHint = new TextBlock { Style = (Style)FindResource("Hint") };
        headings.Children.Add(sectionTitle); headings.Children.Add(sectionHint); header.Children.Add(headings); workspace.Children.Add(header);
        var contents = new StackPanel { Margin = new Thickness(0, 0, 5, 0) };
        sectionScroll = new ScrollViewer
        {
            Content = new Border { Style = (Style)FindResource("Card"), Child = contents, Margin = new Thickness(0, 0, 6, 0),
                Padding = new Thickness(22, 20, 22, 20), VerticalAlignment = VerticalAlignment.Top },
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
        };
        Grid.SetRow(sectionScroll, 1); workspace.Children.Add(sectionScroll);
        var actions = new DockPanel();
        DockPanel.SetDock(Actions, Dock.Right); actions.Children.Add(Actions); actions.Children.Add(status);
        System.Windows.Automation.AutomationProperties.SetLiveSetting(status, System.Windows.Automation.AutomationLiveSetting.Polite);
        var footer = new Border { Style = (Style)FindResource("Card"), Child = actions, Margin = new Thickness(0, 12, 0, 0), Padding = new Thickness(14, 10, 14, 10) };
        Grid.SetRow(footer, 2); workspace.Children.Add(footer);

        var labels = new[] { ("概览", "图标、显示名称、收藏与实例信息"), ("运行设置", "Java、内存与高级启动参数"), ("模组", "已安装模组及管理入口"),
            ("存档", card.Runtime.Isolated ? "管理当前实例的单人世界与键位" : "当前目录的存档与键位由多个实例共享"), ("目录与文件", "游戏目录、存档、资源包与光影"), ("危险操作", "删除当前实例") };
        sections = new (Button, TextBlock, string, string, StackPanel)[labels.Length];
        for (var index = 0; index < labels.Length; index++)
        {
            var section = index;
            var (title, hint) = labels[index];
            var dot = new TextBlock { Text = "●", FontSize = 9, Visibility = Visibility.Collapsed, VerticalAlignment = VerticalAlignment.Center };
            ControlMotion.SetReveal(dot, true);
            dot.SetResourceReference(TextBlock.ForegroundProperty, "AccentInk");
            var row = new DockPanel(); DockPanel.SetDock(dot, Dock.Right); row.Children.Add(dot); row.Children.Add(new TextBlock { Text = title });
            var button = new Button { Content = row, Style = (Style)FindResource("Quiet"), HorizontalContentAlignment = HorizontalAlignment.Stretch,
                Margin = new Thickness(0, 0, 0, 4), Padding = new Thickness(10, 8, 10, 8) };
            System.Windows.Automation.AutomationProperties.SetName(button, title);
            button.Click += (_, _) => SelectSection(section);
            sections[index] = (button, dot, title, hint, panels[index]);
            nav.Children.Add(button);
        }
        // The overview was hosted by FormPage's original scroll viewer.
        ReleaseBody();
        foreach (var panel in panels) contents.Children.Add(panel);
        Content = layout;
        SelectSection(0);
    }

    internal void SelectSection(int index)
    {
        if (worlds.IsExporting && index != SelectedSection) { Feedback("请等待导出完成或取消导出", error: true); return; }
        SelectedSection = index;
        for (var i = 0; i < sections.Length; i++)
        {
            var section = sections[i]; var selected = i == index;
            section.Body.Visibility = selected ? Visibility.Visible : Visibility.Collapsed;
            if (selected) section.Button.SetResourceReference(Control.BackgroundProperty, "AccentSelection");
            else section.Button.ClearValue(Control.BackgroundProperty);
            section.Button.SetResourceReference(Control.ForegroundProperty, selected ? "AccentSelectionInk" : "Ink");
            section.Button.FontWeight = selected ? FontWeights.SemiBold : FontWeights.Normal;
        }
        var current = sections[index]; sectionTitle.Text = current.Title; sectionHint.Text = current.Hint;
        var requiresSave = index < 2;
        sectionMode.Text = requiresSave ? "需保存" : "即时操作";
        sectionMode.SetResourceReference(TextBlock.ForegroundProperty, requiresSave ? "Muted" : "AccentInk");
        sectionBadge.SetResourceReference(Border.BackgroundProperty, requiresSave ? "SelectionBackground" : "AccentSoft");
        sectionScroll.ScrollToTop(); PageTransitions.Enter(sectionScroll, duration: TimeSpan.FromMilliseconds(280));
    }

    protected override bool CanClose() => ConfirmDiscard();

    internal bool ConfirmDiscard(bool closingWindow = false)
    {
        if (worlds.IsExporting) { Feedback("请等待导出完成或取消导出", error: true); return false; }
        return !hasChanges || MessageWindow.Confirm(HostWindow, "放弃实例改动",
        closingWindow ? "这个实例有未保存的设置。确定放弃并关闭启动器？" : "这个实例有未保存的设置。返回时放弃这些改动？",
        closingWindow ? "放弃并关闭" : "放弃并返回");
    }

    internal void ReloadMods()
    {
        var items = ModFiles.List(card.RuntimeDirectory);
        var enabled = items.Count(item => item.Enabled);
        modMetric.Text = $"{items.Count} 个 · {enabled} 启用";
        modSummary.Text = items.Count == 0 ? "此实例暂无模组，可在模组管理中添加。" : $"共 {items.Count} 个模组 · {enabled} 个已启用";
    }
    private void Feedback(string message, bool error = false, bool toast = false)
    {
        status.Text = message;
        status.SetResourceReference(TextBlock.ForegroundProperty, error ? "DangerInk" : "Muted");
        if ((error || toast) && HostWindow is MainWindow main) main.ShowSettingsFeedback(message, error);
    }
    private void Try(Action action) { try { action(); } catch (Exception ex) { Feedback(ex.Message, error: true); } }
    private string? ReadJava() => java.SelectedItem is JavaChoice choice && (java.Text == choice.Display || java.Text == choice.Path) ? choice.Path : java.Text.Trim();
    private sealed record JavaChoice(string? Path, string Display);
}
