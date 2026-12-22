using System;
using System.Windows.Input;

namespace FastWpfGrid;

public class ContextMenuHandlerArgs(
	SelectionRect? selectionRect,
	FastGridCellAddress cell,
	IFastGridModel model,
	MouseButtonEventArgs mouseArgs
) : EventArgs
{
	public SelectionRect? SelectionRect { get; } = selectionRect;
	public FastGridCellAddress Cell { get; } = cell;
	public IFastGridModel Model { get; } = model;
	public MouseButtonEventArgs MouseArgs { get; } = mouseArgs;


	public bool Handled { get; set; } = false;

}
