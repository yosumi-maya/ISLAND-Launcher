using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media.Animation;
using Island.Core;

namespace Island.App;

public partial class MemoryBubble : UserControl
{
    public MemoryBubble(string title, string description, string? amount = null)
    {
        InitializeComponent();
        Headline.Text = title;
        Description.Text = description;
        Amount.Text = amount is null ? "" : " +" + amount;
        AutomationProperties.SetName(this, title + " " + description + Amount.Text);
    }

    internal static MemoryBubble Result(MemoryCleanupResult result, long? before, long? after)
    {
        var title = result.Outcome switch
        {
            MemoryCleanupOutcome.Completed => "清理好啦！",
            MemoryCleanupOutcome.WorkingSetsOnly or MemoryCleanupOutcome.StandbyOnly => "部分清理完成",
            MemoryCleanupOutcome.AuthorizationDeclined or MemoryCleanupOutcome.PermissionDenied => "已跳过清理",
            _ => "内存清理失败"
        };
        var note = result.Outcome switch
        {
            MemoryCleanupOutcome.Completed => "",
            MemoryCleanupOutcome.WorkingSetsOnly => "备用内存清理失败",
            MemoryCleanupOutcome.StandbyOnly => "系统工作集回收失败",
            MemoryCleanupOutcome.AuthorizationDeclined => "已取消管理员授权",
            MemoryCleanupOutcome.PermissionDenied => "未获得所需系统权限",
            _ => result.Detail ?? "请稍后重试或查看日志"
        };
        if (result.Outcome is not (MemoryCleanupOutcome.Completed or MemoryCleanupOutcome.WorkingSetsOnly or MemoryCleanupOutcome.StandbyOnly))
            return new(title, note);

        var prefix = note.Length == 0 ? "" : note + Environment.NewLine;
        var change = after - before;
        if (change is null) return new(title, prefix + "无法读取释放量");
        if (change <= 0) return new(title, prefix + "可用内存未增加");
        return new(title, prefix + "可用内存", change >= 1024 ? $"{change / 1024d:0.00} GB" : $"{change} MB");
    }

    internal void Reveal(TimeSpan? lifetime)
    {
        if (!SystemParameters.ClientAreaAnimation) return;
        var fade = new DoubleAnimationUsingKeyFrames();
        fade.KeyFrames.Add(new LinearDoubleKeyFrame(0, TimeSpan.Zero));
        fade.KeyFrames.Add(new LinearDoubleKeyFrame(1, TimeSpan.FromMilliseconds(180)));
        if (lifetime is TimeSpan duration)
        {
            fade.KeyFrames.Add(new LinearDoubleKeyFrame(1, duration - TimeSpan.FromMilliseconds(220)));
            fade.KeyFrames.Add(new LinearDoubleKeyFrame(0, duration));
        }
        BeginAnimation(OpacityProperty, fade);
    }
}
