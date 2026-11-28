namespace SubCraft.Core;

/// <summary>时间轴绘制用字幕快照（只读，避免控件直接依赖 ViewModel）。</summary>
public sealed record TimelineCueSnapshot(int Id, double Start, double End, string Text, bool Selected);