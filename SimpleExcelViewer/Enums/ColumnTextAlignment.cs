using FastWpfGrid;

namespace SimpleExcelViewer.Enums;

/// <summary>
/// 单列水平文本对齐方式（左 / 中 / 右）。
/// </summary>
public enum ColumnTextAlignment {
	Left = 0,
	Center = 1,
	Right = 2,
}

internal static class ColumnTextAlignmentExtensions {
	public static RenderTextAlignment ToRenderAlignment(this ColumnTextAlignment alignment) => alignment switch {
		ColumnTextAlignment.Center => RenderTextAlignment.Center,
		ColumnTextAlignment.Right => RenderTextAlignment.Right,
		_ => RenderTextAlignment.Left,
	};

	public static ColumnTextAlignment ToColumnAlignment(this RenderTextAlignment alignment) => alignment switch {
		RenderTextAlignment.Center => ColumnTextAlignment.Center,
		RenderTextAlignment.Right => ColumnTextAlignment.Right,
		_ => ColumnTextAlignment.Left,
	};
}
