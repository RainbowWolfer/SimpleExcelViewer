using System;

namespace FastWpfGrid;

public class RowClickEventArgs : EventArgs {
	public int Row;
	public required FastGridControl Grid;
	public bool Handled;
}

public class ColumnClickEventArgs : EventArgs {
	public int Column;
	public required FastGridControl Grid;
	public bool Handled;
}