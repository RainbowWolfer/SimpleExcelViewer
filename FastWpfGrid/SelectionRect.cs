using System;

namespace FastWpfGrid;


public class SelectionRect : ICloneable
{
	public SimpleCellAddress RectFrom { get; set; }
	public SimpleCellAddress RectTo { get; set; }

	public SelectionRect(SimpleCellAddress rectFrom, SimpleCellAddress rectTo)
	{
		RectFrom = rectFrom;
		RectTo = rectTo;
	}

	public SelectionRect(SimpleCellAddress singleCell)
	{
		RectFrom = new SimpleCellAddress(singleCell.Column, singleCell.Row);
		RectTo = new SimpleCellAddress(singleCell.Column, singleCell.Row);
	}

	public bool Contains(int col, int row)
	{
		if (row >= RectFrom.Row && row <= RectTo.Row
			&& col >= RectFrom.Column && col <= RectTo.Column)
		{
			return true;
		}
		return false;
	}

	public int GetCellsCount() => Math.Abs(RectTo.Row - RectFrom.Row + 1) * Math.Abs(RectTo.Column - RectFrom.Column + 1);

	public SimpleCellAddress GetFirstCell() => new(RectFrom.Column, RectFrom.Row);

	public override string ToString() => $"Rect From {RectFrom} > {RectTo}";

	public object Clone() => new SelectionRect(RectFrom.Copy(), RectTo.Copy());

	public SelectionRect Copy() => (SelectionRect)Clone();
}
