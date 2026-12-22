using System;

namespace FastWpfGrid;

[Serializable]
public readonly struct SimpleCellAddress : IEquatable<SimpleCellAddress>, ICloneable {
	public int Column { get; }
	public int Row { get; }

	public SimpleCellAddress(int column, int row) {
		Column = column;
		Row = row;
	}

	public SimpleCellAddress(FastGridCellAddress cell) {
		Column = cell.Column ?? 0;
		Row = cell.Row ?? 0;
	}

	public override bool Equals(object? obj) => obj is SimpleCellAddress address && Equals(address);

	public bool Equals(SimpleCellAddress other) => Column == other.Column && Row == other.Row;

	public override int GetHashCode() => HashCode.Combine(Column, Row);

	public object Clone() => new SimpleCellAddress(Column, Row);

	public SimpleCellAddress Copy() => new(Column, Row);

	public static bool operator ==(SimpleCellAddress left, SimpleCellAddress right) => left.Equals(right);

	public static bool operator !=(SimpleCellAddress left, SimpleCellAddress right) => !left.Equals(right);

	public static implicit operator FastGridCellAddress(SimpleCellAddress cell) => new(cell.Row, cell.Column);

	public override string ToString() => $"({Column}, {Row})";
}