namespace FastWpfGrid;

public readonly struct FastGridCellAddress(int? row, int? col, bool isGridHeader = false) {
	public static readonly FastGridCellAddress Empty = new();
	public static readonly FastGridCellAddress GridHeader = new(row: null, col: null, isGridHeader: true);

	public readonly int? Row = row;
	public readonly int? Column = col;
	public readonly bool IsGridHeader = isGridHeader;

	public bool Equals(FastGridCellAddress other) => Row == other.Row && Column == other.Column && IsGridHeader == other.IsGridHeader;

	public override bool Equals(object? obj) => obj is FastGridCellAddress address && Equals(address);

	public override int GetHashCode() => HashCode.Combine(Row, Column, IsGridHeader);

	public FastGridCellAddress ChangeRow(int? row) => new(row, Column, IsGridHeader);

	public FastGridCellAddress ChangeColumn(int? col) => new(Row, col, IsGridHeader);

	public bool IsCell => Row.HasValue && Column.HasValue;

	public bool IsRowHeader => Row.HasValue && !Column.HasValue;

	public bool IsColumnHeader => Column.HasValue && !Row.HasValue;

	public bool IsEmpty => Row == null && Column == null && !IsGridHeader;

	public bool TestCell(int row, int col) => row == Row && col == Column;

	public static bool operator ==(FastGridCellAddress a, FastGridCellAddress b) => a.Equals(b);

	public static bool operator !=(FastGridCellAddress a, FastGridCellAddress b) => !a.Equals(b);

	public override string ToString() => $"Cell : ({Column}, {Row})";
}