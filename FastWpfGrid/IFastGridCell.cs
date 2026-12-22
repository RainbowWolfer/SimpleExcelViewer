using System.Windows.Media;

namespace FastWpfGrid;

public enum CellDecoration {
	None,
	StrikeOutHorizontal,
}

public enum TooltipVisibilityMode {
	Always,
	OnlyWhenTrimmed,
}

public enum RenderTextAlignment {
	Left,
	Center,
	Right,
}

/// <summary>
/// 零堆分配只读单元格视图模型（值类型，渲染热路径不再产生任何对象与集合分配）。
/// </summary>
public readonly struct FastGridCell {
	public static readonly FastGridCell Empty = default;

	public string? Text { get; init; }
	public Color? BackgroundColor { get; init; }
	public Color? FontColor { get; init; }
	public Color? BorderColor { get; init; }
	public RenderTextAlignment Alignment { get; init; }
	public bool IsBold { get; init; }
	public bool IsItalic { get; init; }
	public CellDecoration Decoration { get; init; }
	public Color? DecorationColor { get; init; }
	public string? ToolTipText { get; init; }
	public TooltipVisibilityMode ToolTipVisibility { get; init; }

	public bool HasContent => !string.IsNullOrEmpty(Text);

	public static FastGridCell CreateText(
		string? text,
		RenderTextAlignment alignment = RenderTextAlignment.Right,
		Color? backgroundColor = null,
		Color? fontColor = null,
		Color? borderColor = null,
		bool isBold = false
	) {
		return new FastGridCell {
			Text = text,
			Alignment = alignment,
			BackgroundColor = backgroundColor,
			FontColor = fontColor,
			BorderColor = borderColor,
			IsBold = isBold,
			ToolTipText = text,
			ToolTipVisibility = TooltipVisibilityMode.OnlyWhenTrimmed,
		};
	}
}