using System.Windows.Controls;
using System.Windows.Input;

namespace FastWpfGrid;

public class DataGridContextMenuItemArgs(
	IFastGridModel model,
	ContextMenu owner,
	MouseButtonEventArgs mouseEventArgs,
	SelectionRect? selectionRect
) {
	public IFastGridModel Model { get; } = model;
	public ContextMenu Owner { get; } = owner;
	public MouseButtonEventArgs MouseEventArgs { get; } = mouseEventArgs;
	public SelectionRect? SelectionRect { get; } = selectionRect;
}