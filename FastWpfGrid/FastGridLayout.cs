using System.Collections.Generic;

namespace FastWpfGrid;

/// <summary>
/// 列宽、滚动位置和行头宽度。跟模型走，外部导入导出后再套回控件。
/// 宽度是 96 DPI 下的逻辑像素，避免换缩放后被再乘一次。
/// </summary>
public class FastGridLayout
{
	/// <summary>行头宽度。null 表示这个模型还没记过，控件用自己的默认宽度。</summary>
	public int? RowHeaderWidth { get; set; }

	/// <summary>第一条可见的滚动行。</summary>
	public int FirstVisibleRowScrollIndex { get; set; }

	/// <summary>第一条可见的滚动列。</summary>
	public int FirstVisibleColumnScrollIndex { get; set; }

	/// <summary>按模型列号记下的列宽。没有记录的列仍按内容计算。</summary>
	public Dictionary<int, int> ColumnWidths { get; set; } = [];
}
