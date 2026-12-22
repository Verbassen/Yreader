using Yreader.Core.Models;

namespace Yreader.App.Windows;

public static class OperationGuide
{
    public sealed record Span(string Text, bool Emphasized);
    public sealed record Section(string Title, string Text, IReadOnlyList<Span> Spans);

    public static IReadOnlyList<Section> Sections(AppSettings settings)
    {
        var text = Build(settings);
        var headings = System.Text.RegularExpressions.Regex.Matches(text,
            @"(?:^|\n\n)(阅读与定位|纯文字透明模式|隐藏与安全恢复|字体匹配|设置与快捷键)\n\n");
        return headings.Select((heading, index) =>
        {
            var body = text[(heading.Index + heading.Length)..(index + 1 < headings.Count ? headings[index + 1].Index : text.Length)].Trim();
            return new Section(heading.Groups[1].Value, body, Emphasize(body, settings));
        }).ToArray();
    }

    private static IReadOnlyList<Span> Emphasize(string text, AppSettings settings)
    {
        var keywords = new[] { "书架外观", "字体匹配", "字距", "按原图", "搜索字体", "Ctrl + F", "单行", "导入", "阅读", "双击书籍", "重新定位源文件", "上一页", "下一页", "分页", "滚动", "目录", "书签",
            "搜索全文", "撤回", "重做", "添加书签", "自动阅读", "暂停自动阅读", "启动", "暂停", "进入与退出", "移动", "缩放",
            "长按正文", "拖动四角", "安全找回", "恢复正常阅读", "尺寸与位置", "点击穿透", "Boss 键", "唤回", "显示 Yreader",
            "关闭按钮", "退出", "点击快捷键框", "点击框外", "全屏", "主题", "昼夜模式", "黑夜模式", "白天模式", "置顶", "背景透明度", "文字透明度",
            "恢复默认设置", "恢复默认快捷键设置", "Ctrl", "Tab", "Esc", "▶", "Ⅱ" };
        var keys = typeof(LocalShortcutSettings).GetProperties().Select(property => (string?)property.GetValue(settings.Shortcuts))
            .Append(BossKey(settings)).Append(ClickThroughKey(settings)).Append(MatchFontKey(settings));
        // Longest match first: custom combinations remain a single bold run, not a bold Ctrl followed by plain text.
        var pattern = string.Join("|", keys.Concat(keywords).Where(value => !string.IsNullOrWhiteSpace(value))
            .Distinct().OrderByDescending(value => value!.Length).Select(value =>
                (char.IsAsciiLetterOrDigit(value![0]) ? "(?<![A-Za-z0-9])" : "") +
                System.Text.RegularExpressions.Regex.Escape(value!) +
                (char.IsAsciiLetterOrDigit(value![^1]) ? "(?![A-Za-z0-9])" : "")));
        var spans = new List<Span>();
        var offset = 0;
        foreach (System.Text.RegularExpressions.Match match in System.Text.RegularExpressions.Regex.Matches(text, pattern))
        {
            if (match.Index > offset) spans.Add(new(text[offset..match.Index], false));
            spans.Add(new(match.Value, true));
            offset = match.Index + match.Length;
        }
        if (offset < text.Length) spans.Add(new(text[offset..], false));
        return spans;
    }
    public static string TransparentMode(AppSettings settings) =>
        $"进入与退出：{settings.Shortcuts.TransparentTextMode}（先激活本窗口）。\n" +
        "移动：长按正文约 0.28 秒后拖动；直接划动用于选择文字。\n" +
        "缩放：按住 Ctrl 并靠近边缘显示淡虚线，拖动四角调整宽、高；松开 Ctrl 或移开鼠标隐藏。\n" +
        "安全找回：右键 Yreader 托盘图标 → 恢复正常阅读。也可以点“操作指南”查看帮助。\n\n" +
        "不按 Ctrl 也可以缩放。长按拖动可在设置中关闭。打开“隐蔽时只显示一行正文”后，用滚轮或翻页键逐行阅读。\n\n" +
        "尺寸与位置：再次进入会记住上次透明窗口尺寸；退出保持当前位置，默认恢复启动尺寸，也可在设置中保留透明窗口尺寸。\n\n" +
        $"透明模式不是点击穿透。点击穿透由 {ClickThroughKey(settings)} 单独切换，开启后鼠标会交给后面的程序；同一全局快捷键关闭。\n\n" +
        "恢复正常阅读不会清空设置或阅读进度，但会关闭鼠标移出隐藏与点击穿透。";

    public static string ClickThroughKey(AppSettings settings) => HotkeyText.Format(
        settings.Hotkeys.FirstOrDefault(key => key.Action == HotkeyAction.ToggleClickThrough) ?? HotkeyBinding.ClickThroughDefault);

    public static string BossKey(AppSettings settings) => HotkeyText.Format(
        settings.Hotkeys.FirstOrDefault(key => key.Action == HotkeyAction.Boss) ?? HotkeyBinding.BossDefault);

    public static string MatchFontKey(AppSettings settings) => HotkeyText.Format(
        settings.Hotkeys.FirstOrDefault(key => key.Action == HotkeyAction.MatchFont) ?? HotkeyBinding.MatchFontDefault);

    public static string ClickThrough(AppSettings settings) =>
        $"开启后，鼠标点击和滚轮将交给窗口后面的程序，不能再靠点击正文操作 Yreader。\n\n关闭：再次按 {ClickThroughKey(settings)}，即使焦点在其他程序中也有效。\n\n备用方式：右键 Yreader 托盘图标，选择“关闭点击穿透”。开启前会检查关闭快捷键是否可用；若被占用，会拒绝开启。";

    public static string EdgeHide(AppSettings settings) =>
        $"阅读时，鼠标移出窗口后约 {settings.EdgeHide.HideDelaySeconds:0.##} 秒隐藏。\n\n唤回：将鼠标移到触发隐藏的显示器的屏幕{EdgeName(settings.EdgeHide.Edge)}边缘，停留约 {settings.EdgeHide.DwellSeconds:0.##} 秒；不是原窗口边缘。\n\n也可以从 Yreader 托盘菜单选择“显示 Yreader”。需要查看帮助时选择“操作指南”，会关闭鼠标移出隐藏与点击穿透，方便重新设置。";

    private static string EdgeName(string edge) => edge.ToLowerInvariant() switch
    {
        "left" => "左", "top" => "上", "bottom" => "下", _ => "右"
    };

    public static string Build(AppSettings settings) =>
        "阅读与定位\n\n" +
        "设置中的“书架外观”可以隐藏封面和首页插画。开启后优先读取 EPUB 自带封面，TXT 和没有可用封面的书沿用本地绘制的书名封面。关闭后，列表仍会显示书名和进度。正文的章首插画可以独立关闭。\n\n" +
        "从书架点击“导入”选择 TXT／EPUB，也可以把文件拖入窗口；点击“阅读”“继续”或双击书籍打开。原文件移动后，可点击“重新定位”，也可从“•••”选择“重新定位源文件”。\n\n" +
        $"上一页：{settings.Shortcuts.PreviousPage} / {settings.Shortcuts.PreviousPageAlternate}；下一页：{settings.Shortcuts.NextPage} / {settings.Shortcuts.NextPageAlternate}。章首向上进入上一章末尾，章末向下进入下一章开头。\n\n" +
        "书架与添加书签之间的按钮切换分页／滚动。侧边栏可切换目录与书签。点击放大镜搜索全文，输入关键词后按回车或再点放大镜。点击书签或搜索结果可跳转，底栏的撤回与重做可切换阅读位置。\n\n" +
        $"添加书签：{settings.Shortcuts.AddBookmark}，或点击书签＋按钮。\n\n" +
        $"自动阅读：底栏 ▶ 启动、Ⅱ 暂停；分页模式按设置的间隔翻页，滚动模式按设置的速度滚动。透明模式下可用托盘“暂停自动阅读”，也可以先按 {settings.Shortcuts.TransparentTextMode} 退出，再用底栏暂停。切换到设置／指南或隐藏软件时也会暂停，不会自行继续。\n\n" +
        "窗口变小时，昼夜模式、全屏等操作仍可在阅读工具栏的“查看选项”中找到。全屏时将鼠标移到屏幕上、下边缘即可显示工具栏和进度条。\n\n" +
        $"主题在设置中选择雾白（默认）或米色护眼；月亮按钮／{settings.Shortcuts.ToggleTheme} 进入当前主题的黑夜模式，太阳按钮返回白天模式，不会把护眼主题切换成默认主题。设置中的“黑夜模式”也可以切换，重启后保留。\n\n" +
        "纯文字透明模式\n\n" + TransparentMode(settings) + "\n\n" +
        "隐藏与安全恢复\n\n" +
        $"Boss 键：{BossKey(settings)} 隐藏，再按一次恢复。它是全局快捷键，其他程序有焦点时也有效；不会在隐藏时弹出教学提示。\n\n" +
        EdgeHide(settings) + "\n\n" + ClickThrough(settings) + "\n\n" +
        "关闭按钮默认隐藏到托盘。需要彻底退出时，请右键托盘选择“退出”。可在设置中改变关闭按钮行为。\n\n" +
        "退出时若正在阅读，下次启动会打开同一本书，恢复阅读位置、窗口大小和位置、侧栏、置顶、全屏或纯文字透明模式。想让下次启动显示书架，请先回到书架再退出。从设置和操作指南退出也会回到书架。点击穿透与自动阅读需要重新开启。\n\n" +
        "字体匹配\n\n" +
        "在匹配卡里点击“搜索字体”或按 Ctrl + F，输入中文或英文字体名的一部分。用方向键移动，按 Enter 选择，Esc 退回卡片。搜索和清除关键词不会改变已选字体。\n\n" +
        $"在托盘或阅读菜单选择“截图匹配排版”，也可以按 {MatchFontKey(settings)} 后直接拖动框选其他应用中清晰的横排正文，再在卡片中对照原图。已有卡片时再按快捷键重新框选，不会直接应用。按 Esc 取消，预览满意后点击应用。混合文字可选择文字组，也可点“重选”。阅读菜单及托盘入口使用同一框选流程。字体、字号、字距、行距与粗细都能分别勾选，默认不勾选字距和行距。字号按屏幕视觉大小换算。\n\n" +
        "匹配字距时，请框选至少四个连续、清晰的汉字。选择“按原图”可按两字中心之间的距离匹配字距。字距框显示的是在字号基础上增加的间隔，0 恢复默认，负值收紧。也可手动输入 −2 到 12，或在阅读页的 Aa 中微调。\n\n" +
        "匹配行距时，请框选同一段内 4–6 行完整正文，避开标题、段落边界和多栏。识别使用缩放后看到的像素距离；目标应用鼠标缩放后需要重新取样。只应用行距时保留字体、字号和段距；同时应用字号时重新换算行高倍数。行高倍数支持 0.5–3，可微调并展开对照。文字不清晰或样本不足时不自动估计，仍可手动设置；小于 1 倍时文字可能重叠。设置中可调字体粗细（400 为常规）；识别窗口可手动调节粗细并实时对照截图，勾选“粗细”后应用，可单独撤销。粗细暂不自动识别，效果取决于字体提供的字重。\n\n" +
        "卡片中的相近候选需要人工确认，截图不能保证唯一确定字体。当前可自动下载思源黑体、思源宋体；点“下载并应用”后后台获取，仅供本软件使用，无需手动安装。其他缺失字体请选择本机相近字体；网络失败可重试，关闭卡片取消。截图和识别均在本机完成。\n\n" +
        "匹配后立即更新当前章节，保留阅读位置和其他样式，卡片内可撤销。未显示章节进入时使用最新样式，接近章末再准备下一章；不会重新解析全书或重建索引。多屏缩放会参与字号换算；模糊、旋转、竖排文字建议重新取样。\n\n" +
        "设置与快捷键\n\n" +
        "设置自动应用并保存。点击快捷键框，直接按下组合键，点击框外或按 Tab 保存；Esc 取消。翻页允许单键，滚轮绑定需要按住修饰键并滚动。组合无效或冲突时，会在输入框旁显示原因，原快捷键保持不变。\n\n" +
        "恢复默认设置：重置所有偏好及快捷键；恢复默认快捷键设置：仅重置窗口内及全局快捷键。两个入口均需确认，不会清除书籍、书签或阅读进度。\n\n" +
        $"窗口内快捷键只在 Yreader 获得焦点时生效：全屏 {settings.Shortcuts.FullScreen}，昼夜模式 {settings.Shortcuts.ToggleTheme}，置顶 {settings.Shortcuts.ToggleTopmost}。Boss、点击穿透与截图匹配字体是全局快捷键。\n\n" +
        $"背景透明度：{settings.Shortcuts.BackgroundOpacityWheel}；文字透明度：{settings.Shortcuts.TextOpacityWheel}。背景透明度滚轮会退出纯文字透明模式，回到可调背景的正常阅读。\n\n" +
        "首次操作说明仅在相应功能第一次使用时出现，可选择不再提示；本页随时可重新查阅。安全恢复不会删除书籍、书签或进度。";
}
