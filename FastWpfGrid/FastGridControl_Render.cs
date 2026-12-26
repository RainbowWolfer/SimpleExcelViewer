using System;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace FastWpfGrid;

public partial class FastGridControl {
	private int _pendingScrollX;
	private int _pendingScrollY;

	private void RenderGrid() {
		if (hasDisposed || _drawBuffer == null) {
			ClearInvalidation();
			return;
		}

		using (BitmapContext context = _drawBuffer.GetBitmapContext()) {
			int colsToRender = VisibleColumnCount;
			int rowsToRender = VisibleRowCount;

			if (_invalidatedCells.Count > 250) {
				_isInvalidatedAll = true;
			}

			if (!_isInvalidated || _isInvalidatedAll) {
				_pendingScrollX = 0;
				_pendingScrollY = 0;
				WriteableBitmapExtensions.ClearContext(context, BackgroundColor);
			} else {
				if (_pendingScrollY != 0) {
					int dy = _pendingScrollY;
					_pendingScrollY = 0;
					ScrollingTool.ScrollYContext(context, dy, GetScrollRect(), BackgroundColor);
					ScrollingTool.ScrollYContext(context, dy, GetRowHeadersScrollRect(), HeaderBackground);
					if (_columnSizes.FrozenCount > 0) {
						ScrollingTool.ScrollYContext(context, dy, GetFrozenColumnsRect(), BackgroundColor);
					}
				}
				if (_pendingScrollX != 0) {
					int dx = _pendingScrollX;
					_pendingScrollX = 0;
					ScrollingTool.ScrollXContext(context, dx, GetScrollRect(), BackgroundColor);
					ScrollingTool.ScrollXContext(context, dx, GetColumnHeadersScrollRect(), HeaderBackground);
					if (_rowSizes.FrozenCount > 0) {
						ScrollingTool.ScrollXContext(context, dx, GetFrozenRowsRect(), BackgroundColor);
					}
				}
			}

			if (ShouldDrawGridHeader()) {
				RenderGridHeader(context);
			}

			// render frozen rows
			for (int row = 0; row < _rowSizes.FrozenCount; row++) {
				for (int col = FirstVisibleColumnScrollIndex + _columnSizes.FrozenCount;
					col < FirstVisibleColumnScrollIndex + _columnSizes.FrozenCount + colsToRender;
					col++
				) {
					if (row < 0 || col < 0 || row >= _realRowCount || col >= _realColumnCount) {
						continue;
					}
					RenderCell(context, row, col);
				}
			}

			// render frozen columns
			for (int row = FirstVisibleRowScrollIndex + _rowSizes.FrozenCount;
				row < FirstVisibleRowScrollIndex + _rowSizes.FrozenCount + rowsToRender;
				row++
			) {
				for (int col = 0; col < _columnSizes.FrozenCount; col++) {
					if (row < 0 || col < 0 || row >= _realRowCount || col >= _realColumnCount) {
						continue;
					}
					if (!ShouldDrawCell(row, col)) {
						continue;
					}
					RenderCell(context, row, col);
				}
			}

			// render cells
			for (int row = FirstVisibleRowScrollIndex + _rowSizes.FrozenCount; row < FirstVisibleRowScrollIndex + _rowSizes.FrozenCount + rowsToRender; row++) {
				if (row < 0 || row >= _realRowCount) {
					continue;
				}
				for (int col = FirstVisibleColumnScrollIndex + _columnSizes.FrozenCount; col < FirstVisibleColumnScrollIndex + _columnSizes.FrozenCount + colsToRender; col++) {
					if (col < 0 || col >= _realColumnCount) {
						continue;
					}
					if (!ShouldDrawCell(row, col)) {
						continue;
					}
					RenderCell(context, row, col);
				}
			}

			// render frozen row headers
			for (int row = 0; row < _rowSizes.FrozenCount; row++) {
				if (row < 0 || row >= _realRowCount || !ShouldDrawRowHeader(row)) {
					continue;
				}
				RenderRowHeader(context, row);
			}

			// render row headers
			for (int row = FirstVisibleRowScrollIndex + _rowSizes.FrozenCount; row < FirstVisibleRowScrollIndex + _rowSizes.FrozenCount + rowsToRender; row++) {
				if (row < 0 || row >= _realRowCount || !ShouldDrawRowHeader(row)) {
					continue;
				}
				RenderRowHeader(context, row);
			}

			// render frozen column headers
			for (int col = 0; col < _columnSizes.FrozenCount; col++) {
				if (col < 0 || col >= _realColumnCount || !ShouldDrawColumnHeader(col)) {
					continue;
				}
				RenderColumnHeader(context, col);
			}

			// render column headers
			for (int col = FirstVisibleColumnScrollIndex + _columnSizes.FrozenCount; col < FirstVisibleColumnScrollIndex + _columnSizes.FrozenCount + colsToRender; col++) {
				if (col < 0 || col >= _realColumnCount || !ShouldDrawColumnHeader(col)) {
					continue;
				}
				RenderColumnHeader(context, col);
			}
		}

		ClearInvalidation();
		FinishInvalidating?.Invoke();
		Model?.OnInvalidatingFinished();
	}

	private void RenderGridHeader(BitmapContext context) {
		if (Model == null) {
			return;
		}

		FastGridCell cell = Model.GetGridHeader(this);
		IntRect rect = GetGridHeaderRect();
		RenderCellCore(context, cell, rect, null, HeaderBackground, FastGridCellAddress.GridHeader);
	}

	private void RenderColumnHeader(BitmapContext context, int col) {
		if (!TryGetColumnHeader(col, out FastGridCell cell)) {
			return;
		}

		Color? selectedBgColor = col == CurrentCell.Column ? HeaderCurrentBackground : null;
		Color? hoverColor = col == _mouseOverColumnHeader ? MouseOverRowColor : null;
		IntRect rect = GetColumnHeaderRect(col);

		RenderCellCore(
			context,
			cell,
			rect,
			selectedTextColor: null,
			bgColor: hoverColor ?? selectedBgColor ?? cell.BackgroundColor ?? HeaderBackground,
			cellAddr: new FastGridCellAddress(null, col)
		);
	}

	private void RenderRowHeader(BitmapContext context, int row) {
		if (!TryGetRowHeader(row, out FastGridCell cell)) {
			return;
		}

		Color? selectedBgColor = row == CurrentCell.Row ? HeaderCurrentBackground : null;
		Color? hoverColor = row == _mouseOverRowHeader ? MouseOverRowColor : null;
		IntRect rect = GetRowHeaderRect(row);

		RenderCellCore(
			context,
			cell,
			rect,
			selectedTextColor: null,
			bgColor: hoverColor ?? selectedBgColor ?? cell.BackgroundColor ?? HeaderBackground,
			cellAddr: new FastGridCellAddress(row, null)
		);
	}

	private void RenderCell(BitmapContext context, int row, int col) {
		if (!TryGetCell(row, col, out FastGridCell cell)) {
			return;
		}

		IntRect rect = GetCellRect(row, col);
		Color? selectedBgColor = null;
		Color? selectedTextColor = null;
		Color? hoverRowColor = null;

		if (CurrentCell.TestCell(row, col) || Selection.Contains(col, row)) {
			selectedBgColor = SelectedColor;
			selectedTextColor = SelectedTextColor;
		}

		if (EnableMouseHoverCellBackground && (row == _mouseOverRow || col == _mouseOverColumn)) {
			hoverRowColor = MouseOverRowColor;
		}

		RenderCellCore(
			context,
			cell,
			rect,
			selectedTextColor: selectedTextColor,
			bgColor: selectedBgColor ?? hoverRowColor ?? cell.BackgroundColor ?? GetAlternateBackground(row),
			cellAddr: new FastGridCellAddress(row, col)
		);
	}

	private int GetCellContentHeight(in FastGridCell cell) {
		string? text = cell.Text;
		GlyphFont font = GetFont(cell.IsBold, cell.IsItalic);
		if (string.IsNullOrEmpty(text)) {
			return font.TextHeight;
		}
		return Math.Max(font.TextHeight, font.GetTextHeight(text));
	}

	private int GetCellContentWidth(in FastGridCell cell, int? maxSize = null) {
		string? text = cell.Text;
		if (string.IsNullOrEmpty(text)) {
			return 0;
		}
		GlyphFont font = GetFont(cell.IsBold, cell.IsItalic);
		return font.GetTextWidth(text.AsSpan(), maxSize);
	}

	private void RenderCellCore(
		BitmapContext context,
		in FastGridCell cell,
		IntRect rect,
		Color? selectedTextColor,
		Color bgColor,
		FastGridCellAddress cellAddr
	) {
		bool isHoverCell = !cellAddr.IsEmpty && cellAddr == _mouseOverCell;
		if (isHoverCell) {
			_mouseOverCellIsTrimmed = false;
		}

		WriteableBitmapExtensions.DrawRectangleContext(context, rect, GridLineColor);
		IntRect interior = rect.GrowSymmetrical(-1, -1);
		if (interior.Width <= 0 || interior.Height <= 0) {
			return;
		}

		WriteableBitmapExtensions.FillRectangleContext(context, interior, bgColor);

		if (cell.BorderColor is Color highlightBorder) {
			WriteableBitmapExtensions.DrawRectangleContext(context, interior, highlightBorder);
		}

		string? text = cell.Text;
		if (!string.IsNullOrEmpty(text)) {
			IntRect rectContent = GetContentRect(rect);
			if (rectContent.Width > 0 && rectContent.Height > 0) {
				GlyphFont font = GetFont(cell.IsBold, cell.IsItalic);
				int firstNewlineIdx = text.IndexOf('\n');
				bool isMultiLine = firstNewlineIdx >= 0;
				bool collapseToSingleLine = isMultiLine && rectContent.Height < (font.LineHeight * 2);

				int leftPos = rectContent.Left;
				int rightPos = rectContent.Right;
				int maxRenderedWidth = 0;

				Color effectiveFontColor = selectedTextColor ?? cell.FontColor ?? CellFontColor;
				Color? clearTypeBg = UseClearType ? bgColor : null;
				RenderTextAlignment alignment = cell.Alignment;

				if (collapseToSingleLine) {
					// 单行等高行内遇到多行文本时，以零分配 Span 切片在同一基线串联绘制并以 ↵ 分隔，避免首末行被上下各裁掉一半
					int singleTop = rectContent.Top + ((rectContent.Height - font.LineHeight) / 2);
					ReadOnlySpan<char> separatorSpan = " \u21B5 ".AsSpan();
					int separatorWidth = font.GetTextWidth(separatorSpan, _columnSizes.MaxSize);
					Color separatorColor = Color.FromArgb(
						(byte)((effectiveFontColor.A * 165) / 255),
						effectiveFontColor.R,
						effectiveFontColor.G,
						effectiveFontColor.B
					);

					int curX = leftPos;
					bool hasDrawnSegment = false;
					ReadOnlySpan<char> remaining = text.AsSpan();
					while (true) {
						int nl = remaining.IndexOf('\n');
						ReadOnlySpan<char> line = nl >= 0 ? remaining[..nl] : remaining;
						if (line.Length > 0 && line[^1] == '\r') {
							line = line[..^1];
						}

						if (line.Length > 0) {
							if (hasDrawnSegment) {
								if (curX < rightPos) {
									LetterGlyphTool.DrawStringContext(
										context,
										curX,
										singleTop,
										rectContent,
										separatorColor,
										clearTypeBg,
										font,
										separatorSpan
									);
								}
								curX += separatorWidth;
							}

							int segWidth = font.GetTextWidth(line, _columnSizes.MaxSize);
							if (curX < rightPos) {
								LetterGlyphTool.DrawStringContext(
									context,
									curX,
									singleTop,
									rectContent,
									effectiveFontColor,
									clearTypeBg,
									font,
									line
								);
							}
							curX += segWidth;
							hasDrawnSegment = true;
						}

						if (nl < 0 || curX >= rightPos) {
							break;
						}
						remaining = remaining[(nl + 1)..];
					}
					maxRenderedWidth = curX - leftPos;
				} else {
					int textHeight = isMultiLine ? font.GetTextHeight(text) : font.LineHeight;
					int top = Math.Max(rectContent.Top, rectContent.Top + ((rectContent.Height - textHeight) / 2));

					ReadOnlySpan<char> remaining = text.AsSpan();
					int lineTop = top;
					while (true) {
						int newlineIdx = remaining.IndexOf('\n');
						ReadOnlySpan<char> line = newlineIdx >= 0 ? remaining[..newlineIdx] : remaining;
						if (line.Length > 0 && line[^1] == '\r') {
							line = line[..^1];
						}

						if (line.Length > 0 && lineTop <= rectContent.Bottom) {
							int lineWidth = font.GetTextWidth(line, _columnSizes.MaxSize);
							if (lineWidth > maxRenderedWidth) {
								maxRenderedWidth = lineWidth;
							}

							int startX = alignment switch {
								RenderTextAlignment.Left => leftPos,
								RenderTextAlignment.Center => leftPos + ((rightPos - leftPos - lineWidth) / 2),
								RenderTextAlignment.Right => rightPos - lineWidth,
								_ => leftPos,
							};
							if (startX < leftPos) {
								startX = leftPos;
							}

							LetterGlyphTool.DrawStringContext(
								context,
								startX,
								lineTop,
								rectContent,
								effectiveFontColor,
								clearTypeBg,
								font,
								line
							);
						}

						if (newlineIdx < 0) {
							break;
						}
						remaining = remaining[(newlineIdx + 1)..];
						lineTop += font.LineHeight;
					}
				}

				if (isHoverCell) {
					_mouseOverCellIsTrimmed = collapseToSingleLine || maxRenderedWidth > rectContent.Width;
				}
			}
		}
	}

	private void ScrollContent(int row, int column) {
		if (_drawBuffer == null || (row == FirstVisibleRowScrollIndex && column == FirstVisibleColumnScrollIndex)) {
			return;
		}

		if (row != FirstVisibleRowScrollIndex && !_isInvalidatedAll && column == FirstVisibleColumnScrollIndex
			&& _pendingScrollX == 0
			&& Math.Abs(row - FirstVisibleRowScrollIndex) * 2 < VisibleRowCount) {
			using (InvalidationContext ctx = CreateInvalidationContext()) {
				int scrollY = _rowSizes.GetScroll(FirstVisibleRowScrollIndex, row);
				_rowSizes.InvalidateAfterScroll(FirstVisibleRowScrollIndex, row, InvalidateRow, GridScrollAreaHeight);
				FirstVisibleRowScrollIndex = row;
				_pendingScrollY += scrollY;
			}
			if (CountVisibleRowHeights()) {
				InvalidateAll();
			}
			OnScrolledModelRows();
			RememberScroll();
			return;
		}

		if (column != FirstVisibleColumnScrollIndex && !_isInvalidatedAll && row == FirstVisibleRowScrollIndex
			&& _pendingScrollY == 0
			&& Math.Abs(column - FirstVisibleColumnScrollIndex) * 2 < VisibleColumnCount) {
			using (InvalidationContext ctx = CreateInvalidationContext()) {
				int scrollX = _columnSizes.GetScroll(FirstVisibleColumnScrollIndex, column);
				_columnSizes.InvalidateAfterScroll(FirstVisibleColumnScrollIndex, column, InvalidateColumn, GridScrollAreaWidth);
				FirstVisibleColumnScrollIndex = column;
				_pendingScrollX += scrollX;
			}
			OnScrolledModelColumns();
			RememberScroll();
			return;
		}

		bool changedRow = FirstVisibleRowScrollIndex != row;
		bool changedCol = FirstVisibleColumnScrollIndex != column;

		using (InvalidationContext ctx = CreateInvalidationContext()) {
			FirstVisibleRowScrollIndex = row;
			FirstVisibleColumnScrollIndex = column;
			CountVisibleRowHeights();
			InvalidateAll();
		}

		if (changedRow) {
			OnScrolledModelRows();
		}
		if (changedCol) {
			OnScrolledModelColumns();
		}

		RememberScroll();
	}
}