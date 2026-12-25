using System;
using System.Collections.Generic;
using System.Linq;

namespace FastWpfGrid;

public class SeriesSizeItem
{
	public int ScrollIndex = -1;
	public int ModelIndex;
	public int FrozenIndex = -1;
	public int Size;
	public int Position;

	public int EndPosition => Position + Size;
}

/// <summary>
/// Manager to hold column/row sizes and indexes <br />
/// Terminology:  <br />
/// ModelIndex - index in model <br />
/// ScrollIndex - index in scroll are (=RealIndex-FrozenCount) <br />
/// FrozenIndex - index in frozen area <br />
/// RealIndex - index in frozen and scroll area (first are frozen items, than scroll items) <br />
/// Grid uses mostly RealIndex
/// </summary>
public class SeriesSizes : IDisposable
{
	private readonly Dictionary<int, int> _sizeOverridesByModelIndex = [];
	private int _count;
	public int DefaultSize;
	public int? MaxSize;
	private List<int>? _hiddenAndFrozenModelIndexes;
	private List<int>? _frozenModelIndexes;

	// these items are updated in BuildIndex()
	private readonly List<SeriesSizeItem> _scrollItems = [];
	private List<int> _positions = [];
	private List<int> _scrollIndexes = [];
	private readonly List<SeriesSizeItem> _frozenItems = [];

	public int Count
	{
		get => _count;
		set => _count = value;
	}

	public int ScrollCount => _count - (_hiddenAndFrozenModelIndexes != null ? _hiddenAndFrozenModelIndexes.Count : 0);

	public int FrozenCount => _frozenModelIndexes != null ? _frozenModelIndexes.Count : 0;

	public int FrozenSize
	{
		get { return _frozenItems.Sum(x => x.Size); }
	}

	public int RealCount => FrozenCount + ScrollCount;

	public int GetAllFrozenHeight()
	{
		if (_frozenItems.Count == 0)
		{
			return 0;
		}
		return _frozenItems.OrderByDescending(x => x.EndPosition).First().EndPosition;
	}

	public void Clear()
	{
		_scrollItems.Clear();
		_sizeOverridesByModelIndex.Clear();
		_positions.Clear();
		_scrollIndexes.Clear();
		_frozenItems.Clear();
		_hiddenAndFrozenModelIndexes = null;
		_frozenModelIndexes = null;
	}

	public void PutSizeOverride(int modelIndex, int size)
	{
		if (MaxSize.HasValue && size > MaxSize)
		{
			size = MaxSize.Value;
		}

		if (!_sizeOverridesByModelIndex.TryGetValue(modelIndex, out int current) || size > current)
		{
			_sizeOverridesByModelIndex[modelIndex] = size;
		}
	}

	public void BuildIndex()
	{
		_scrollItems.Clear();

		_scrollIndexes = [.. _sizeOverridesByModelIndex.Keys.Select(ModelToReal).Select(x => x - FrozenCount).Where(x => x >= 0)];
		_scrollIndexes.Sort();

		int lastScrollIndex = -1;
		int lastEndPosition = 0;

		foreach (int scrollIndex in _scrollIndexes)
		{
			int modelIndex = RealToModel(scrollIndex + FrozenCount);
			int size = _sizeOverridesByModelIndex[modelIndex];
			SeriesSizeItem item = new()
			{
				ScrollIndex = scrollIndex,
				ModelIndex = modelIndex,
				Size = size,
				Position = lastEndPosition + ((scrollIndex - lastScrollIndex - 1) * DefaultSize),
			};
			_scrollItems.Add(item);
			lastScrollIndex = scrollIndex;
			lastEndPosition = item.EndPosition;
		}

		_positions = [.. _scrollItems.Select(x => x.Position)];


		_frozenItems.Clear();
		int lastPos = 0;
		int frozenCount = _frozenModelIndexes?.Count ?? 0;
		for (int i = 0; i < frozenCount; i++)
		{
			int modelIndex = _frozenModelIndexes![i];
			int size = GetSizeByModelIndex(modelIndex);
			SeriesSizeItem item = new()
			{
				FrozenIndex = i,
				ModelIndex = modelIndex,
				Size = size,
				Position = lastPos,
			};
			_frozenItems.Add(item);
			lastPos += size;
		}
	}

	public int GetScrollIndexOnPosition(int position)
	{
		int itemOrder = _positions.BinarySearch(position);
		if (itemOrder >= 0)
		{
			return itemOrder;
		}

		itemOrder = ~itemOrder; // bitwise complement - index is next larger index
		if (itemOrder == 0)
		{
			return Steps(position);
		}

		if (position <= _scrollItems[itemOrder - 1].EndPosition)
		{
			return _scrollItems[itemOrder - 1].ScrollIndex;
		}

		return Steps(position - _scrollItems[itemOrder - 1].Position) + _scrollItems[itemOrder - 1].ScrollIndex;

		int Steps(int distance)
		{
			if (DefaultSize <= 0)
			{
				return 0;
			}

			return distance / DefaultSize;
		}
	}

	public int GetFrozenIndexOnPosition(int position)
	{
		foreach (SeriesSizeItem item in _frozenItems)
		{
			if (position >= item.Position && position <= item.EndPosition)
			{
				return item.FrozenIndex;
			}
		}
		return -1;
	}

	public int GetSizeSum(int startScrollIndex, int endScrollIndex)
	{
		int order1 = _scrollIndexes.BinarySearch(startScrollIndex);
		int order2 = _scrollIndexes.BinarySearch(endScrollIndex);

		int count = endScrollIndex - startScrollIndex;


		if (order1 < 0)
		{
			order1 = ~order1;
		}

		if (order2 < 0)
		{
			order2 = ~order2;
		}

		int result = 0;

		for (int i = order1; i <= order2; i++)
		{
			if (i < 0)
			{
				continue;
			}

			if (i >= _scrollItems.Count)
			{
				continue;
			}

			SeriesSizeItem item = _scrollItems[i];
			if (item.ScrollIndex < startScrollIndex)
			{
				continue;
			}

			if (item.ScrollIndex >= endScrollIndex)
			{
				continue;
			}

			result += item.Size;
			count--;
		}

		result += count * DefaultSize;
		return result;
	}

	public int GetSizeByModelIndex(int modelIndex)
	{
		if (_sizeOverridesByModelIndex.TryGetValue(modelIndex, out int size))
		{
			return size;
		}

		return DefaultSize;
	}

	public int GetSizeByScrollIndex(int scrollIndex) => GetSizeByRealIndex(scrollIndex + FrozenCount);

	public int GetSizeByRealIndex(int realIndex)
	{
		int modelIndex = RealToModel(realIndex);
		return GetSizeByModelIndex(modelIndex);
	}

	public int GetScroll(int sourceScrollIndex, int targetScrollIndex)
	{
		if (sourceScrollIndex < targetScrollIndex)
		{
			int sum = 0;
			for (int i = sourceScrollIndex; i < targetScrollIndex; i++)
			{
				sum += GetSizeByScrollIndex(i);
			}
			return -sum;
		}
		else
		{
			int sum = 0;
			for (int i = targetScrollIndex; i < sourceScrollIndex; i++)
			{
				sum += GetSizeByScrollIndex(i);
			}
			return sum;
		}
	}

	public int GetPositionByRealIndex(int realIndex)
	{
		if (realIndex < 0)
		{
			return 0;
		}

		if (realIndex < FrozenCount)
		{
			return _frozenItems[realIndex].Position;
		}

		return GetPositionByScrollIndex(realIndex - FrozenCount);
	}

	public int GetPositionByScrollIndex(int scrollIndex)
	{
		int order = _scrollIndexes.BinarySearch(scrollIndex);
		if (order >= 0)
		{
			return _scrollItems[order].Position;
		}

		order = ~order;
		order--;
		if (order < 0)
		{
			return scrollIndex * DefaultSize;
		}

		return _scrollItems[order].EndPosition + ((scrollIndex - _scrollItems[order].ScrollIndex - 1) * DefaultSize);
	}

	public int GetVisibleScrollCount(int firstVisibleIndex, int viewportSize)
	{
		int res = 0;
		int index = firstVisibleIndex;
		int count = 0;
		while (res < viewportSize && index < ScrollCount)
		{
			res += GetSizeByScrollIndex(index);
			index++;
			count++;
		}
		return count;
	}

	public int GetVisibleScrollCountReversed(int lastVisibleIndex, int viewportSize)
	{
		int res = 0;
		int index = lastVisibleIndex;
		int count = 0;
		while (res < viewportSize && index >= 0)
		{
			res += GetSizeByScrollIndex(index);
			index--;
			count++;
		}
		return count;
	}

	public void InvalidateAfterScroll(int oldFirstVisible, int newFirstVisible, Action<int> invalidate, int viewportSize)
	{
		if (newFirstVisible > oldFirstVisible)
		{
			int oldVisibleCount = GetVisibleScrollCount(oldFirstVisible, viewportSize);
			int newVisibleCount = GetVisibleScrollCount(newFirstVisible, viewportSize);

			for (int i = oldFirstVisible + oldVisibleCount - 1; i < newFirstVisible + newVisibleCount; i++)
			{
				invalidate(i + FrozenCount);
			}
		}
		else
		{
			for (int i = newFirstVisible; i <= oldFirstVisible; i++)
			{
				invalidate(i + FrozenCount);
			}
		}
	}

	public bool IsWholeInView(int firstVisibleIndex, int index, int viewportSize)
	{
		int res = 0;
		int testedIndex = firstVisibleIndex;
		while (res < viewportSize && testedIndex < Count)
		{
			res += GetSizeByScrollIndex(testedIndex);
			if (testedIndex == index)
			{
				return res <= viewportSize;
			}

			testedIndex++;
		}
		return false;
	}

	public int ScrollInView(int firstVisibleIndex, int scrollIndex, int viewportSize)
	{
		if (IsWholeInView(firstVisibleIndex, scrollIndex, viewportSize))
		{
			return firstVisibleIndex;
		}

		if (scrollIndex < firstVisibleIndex)
		{
			return scrollIndex;
		}

		// scroll to the end
		int res = 0;
		int testedIndex = scrollIndex;
		while (res < viewportSize && testedIndex >= 0)
		{
			int size = GetSizeByScrollIndex(testedIndex);
			if (res + size > viewportSize)
			{
				return testedIndex + 1;
			}

			testedIndex--;
			res += size;
		}

		if (res >= viewportSize && testedIndex < scrollIndex)
		{
			return testedIndex + 1;
		}

		return firstVisibleIndex;
	}

	public void Resize(int realIndex, int newSize)
	{
		if (realIndex < 0)
		{
			return;
		}

		int modelIndex = RealToModel(realIndex);
		if (modelIndex < 0)
		{
			return;
		}

		if (newSize < 0)
		{
			newSize = 0;
		}

		// can be done more effectively
		_sizeOverridesByModelIndex[modelIndex] = newSize;
		BuildIndex();
	}

	public void ResizeNoBuild(int realIndex, int newSize)
	{
		if (realIndex < 0)
		{
			return;
		}

		int modelIndex = RealToModel(realIndex);
		if (modelIndex < 0)
		{
			return;
		}

		if (newSize < 0)
		{
			newSize = 0;
		}

		_sizeOverridesByModelIndex[modelIndex] = newSize;
	}

	public void ResizeNoBuild(int newSize)
	{
		int[] keys = [.. _sizeOverridesByModelIndex.Keys];
		foreach (int item in keys)
		{
			_sizeOverridesByModelIndex[item] = newSize;
		}
	}

	public void SetExtraordinaryIndexes(HashSet<int> hidden, HashSet<int> frozen)
	{
		// 序号超出当前行数时不能算进冻结或隐藏，否则会去画不存在的行头。
		bool IsInModel(int index)
		{
			return index >= 0 && index < _count;
		}

		_hiddenAndFrozenModelIndexes = [.. hidden.Where(IsInModel)];
		_frozenModelIndexes = [.. frozen.Where(x => IsInModel(x) && !hidden.Contains(x))];
		_hiddenAndFrozenModelIndexes.AddRange(_frozenModelIndexes);

		_frozenModelIndexes.Sort();
		_hiddenAndFrozenModelIndexes.Sort();

		if (_hiddenAndFrozenModelIndexes.Count == 0)
		{
			_hiddenAndFrozenModelIndexes = null;
		}

		if (_frozenModelIndexes.Count == 0)
		{
			_frozenModelIndexes = null;
		}

		BuildIndex();
	}

	public int RealToModel(int realIndex)
	{
		if (_hiddenAndFrozenModelIndexes == null && _frozenModelIndexes == null)
		{
			return realIndex;
		}

		if (realIndex < 0)
		{
			return -1;
		}

		if (realIndex < FrozenCount && _frozenModelIndexes != null)
		{
			return _frozenModelIndexes[realIndex];
		}

		if (_hiddenAndFrozenModelIndexes == null)
		{
			return realIndex;
		}

		realIndex -= FrozenCount;
		foreach (int hidItem in _hiddenAndFrozenModelIndexes)
		{
			if (realIndex < hidItem)
			{
				return realIndex;
			}

			realIndex++;
		}
		return realIndex;
	}

	public int ModelToReal(int modelIndex)
	{
		if (_hiddenAndFrozenModelIndexes == null && _frozenModelIndexes == null)
		{
			return modelIndex;
		}

		if (modelIndex < 0)
		{
			return -1;
		}

		int frozenIndex = _frozenModelIndexes != null ? _frozenModelIndexes.IndexOf(modelIndex) : -1;
		if (frozenIndex >= 0)
		{
			return frozenIndex;
		}

		if (_hiddenAndFrozenModelIndexes == null)
		{
			return modelIndex;
		}

		int hiddenIndex = _hiddenAndFrozenModelIndexes.BinarySearch(modelIndex);
		if (hiddenIndex >= 0)
		{
			return -1;
		}

		hiddenIndex = ~hiddenIndex;
		if (hiddenIndex >= 0)
		{
			return modelIndex - hiddenIndex + FrozenCount;
		}

		return modelIndex;
	}

	public int GetFrozenPosition(int frozenIndex) => _frozenItems[frozenIndex].Position;

	/// <summary>
	/// Determines whether [has size override] [the specified model index].
	/// </summary>
	/// <param name="modelIndex">Index of the model.</param>
	/// <returns>
	///   <c>true</c> if [has size override] [the specified model index]; otherwise, <c>false</c>.
	/// </returns>
	public bool HasSizeOverride(int modelIndex) => _sizeOverridesByModelIndex.ContainsKey(modelIndex);

	public bool IsVisible(int testedRealIndex, int firstVisibleScrollIndex, int viewportSize)
	{
		if (testedRealIndex < 0)
		{
			return false;
		}

		if (testedRealIndex >= 0 && testedRealIndex < FrozenCount)
		{
			return true;
		}

		int scrollIndex = testedRealIndex - FrozenCount;
		int onPageIndex = scrollIndex - firstVisibleScrollIndex;
		return onPageIndex >= 0 && onPageIndex < GetVisibleScrollCount(firstVisibleScrollIndex, viewportSize);
	}

	public bool IsIndexFrozen(int index)
	{
		if (_frozenModelIndexes == null)
		{
			return false;
		}
		return _frozenModelIndexes.Contains(index);
	}

	public void Dispose()
	{
		_sizeOverridesByModelIndex?.Clear();
		_hiddenAndFrozenModelIndexes?.Clear();
		_frozenModelIndexes?.Clear();
		_scrollItems?.Clear();
		_positions?.Clear();
		_scrollIndexes?.Clear();
		_frozenItems?.Clear();
	}
}
