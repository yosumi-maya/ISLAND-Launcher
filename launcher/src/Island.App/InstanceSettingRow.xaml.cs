using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace Island.App;

public partial class InstanceSettingRow : UserControl
{
    public InstanceSettingRow(string title, UIElement editor, string description)
    {
        InitializeComponent();
        TitleText.Text = title;
        EditorHost.Content = editor;
        DescriptionText.Text = description;
        AutomationProperties.SetName(Toggle, title);
        AutomationProperties.SetHelpText(Toggle, description);
        IsEnabledChanged += (_, e) =>
        {
            if (e.NewValue is false) Expanded = false;
        };
    }

    public string Summary
    {
        get => SummaryText.Text;
        set
        {
            SummaryText.Text = value;
            SummaryText.ToolTip = value;
            AutomationProperties.SetItemStatus(Toggle, value);
        }
    }
    public bool Expanded { get => Toggle.IsChecked == true; set => Toggle.IsChecked = value && IsEnabled; }

    private void ToggleChanged(object sender, RoutedEventArgs e)
    {
        if (Details is null) return;
        Details.Visibility = Expanded ? Visibility.Visible : Visibility.Collapsed;
        ControlMotion.SetAngle(Arrow, Expanded ? 180 : 0);
        if (Expanded) PageTransitions.Enter(Details);
    }
}
