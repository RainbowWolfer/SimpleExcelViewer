using RW.Common.WPF.Helpers;
using SimpleExcelViewer.Enums;
using SimpleExcelViewer.Interfaces;
using SimpleExcelViewer.Localization;
using SimpleExcelViewer.Models;
using SimpleExcelViewer.Mvvm;
using SimpleExcelViewer.ViewModels;
using SimpleExcelViewer.ViewModelServices;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace SimpleExcelViewer.Views.Dialogs;

public partial class ManageColumnsDialog : UserControl {
	public ManageColumnsDialog() {
		InitializeComponent();
		DataContext = new ManageColumnsDialogViewModel();
	}

	private static bool IsInlineInteractiveControl(DependencyObject? source, DependencyObject stopAt) {
		for (DependencyObject? current = source; current is not null && !ReferenceEquals(current, stopAt); current = ViewHelper.GetParent(current)) {
			if (current is CheckBox or ComboBox) {
				return true;
			}
		}
		return false;
	}

	private void ListBoxItem_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e) {
		if (sender is not ListBoxItem listBoxItem || listBoxItem.DataContext is not ColumnConfigItem item) {
			return;
		}

		if (IsInlineInteractiveControl(e.OriginalSource as DependencyObject, listBoxItem)) {
			// 点击未选中行内的勾选框/下拉框且未按 Ctrl/Shift 时，先将选区切换到该单行，避免误批量改动旧选区；
			// 若点击的本身就是已多选行之一，则保持现有多选不变，触发多选同步批量修改。
			if (!item.IsSelected && (Keyboard.Modifiers & (ModifierKeys.Control | ModifierKeys.Shift)) == 0) {
				ColumnsListBox.UnselectAll();
				item.IsSelected = true;
			}
		}
	}

	private void ListBoxItem_PreviewMouseRightButtonDown(object sender, MouseButtonEventArgs e) {
		if (sender is not ListBoxItem listBoxItem || listBoxItem.DataContext is not ColumnConfigItem item) {
			return;
		}

		if (!item.IsSelected) {
			ColumnsListBox.UnselectAll();
			item.IsSelected = true;
		}
		listBoxItem.Focus();
	}

	private void ColumnsListBox_SelectionChanged(object sender, SelectionChangedEventArgs e) {
		if (DataContext is ManageColumnsDialogViewModel vm) {
			vm.NotifySelectionChanged();
		}
	}

	private void HeaderCheckBox_Click(object sender, RoutedEventArgs e) {
		if (DataContext is ManageColumnsDialogViewModel vm) {
			vm.ToggleAllDisplayedVisibility();
			e.Handled = true;
		}
	}

	private void ColumnsListBox_PreviewKeyDown(object sender, KeyEventArgs e) {
		if (DataContext is not ManageColumnsDialogViewModel vm) {
			return;
		}

		if (e.Key == Key.Space && (Keyboard.Modifiers & (ModifierKeys.Control | ModifierKeys.Alt)) == 0) {
			if (IsInlineInteractiveControl(e.OriginalSource as DependencyObject, ColumnsListBox)) {
				return;
			}
			vm.ToggleSelectedVisibilityBySpace();
			e.Handled = true;
		} else if (e.Key == Key.Up && (Keyboard.Modifiers & ModifierKeys.Alt) != 0) {
			if (vm.MoveUpCommand.CanExecute(null)) {
				vm.MoveUpCommand.Execute(null);
				e.Handled = true;
			}
		} else if (e.Key == Key.Down && (Keyboard.Modifiers & ModifierKeys.Alt) != 0) {
			if (vm.MoveDownCommand.CanExecute(null)) {
				vm.MoveDownCommand.Execute(null);
				e.Handled = true;
			}
		}
	}
}

public record class ManageColumnsDialogParameter(TableModel TableModel) {
	public IReadOnlyList<int>? VisibleColumns { get; set; }
	public IReadOnlyDictionary<int, ColumnTextAlignment>? AlignmentOverrides { get; set; }
}

internal sealed class ManageColumnsDialogViewModel : DialogViewModelOkCancel<ManageColumnsDialogParameter> {
	public static IReadOnlyList<ColumnTextAlignment> AlignmentOptions { get; } = [
		ColumnTextAlignment.Left,
		ColumnTextAlignment.Center,
		ColumnTextAlignment.Right,
	];

	private readonly List<ColumnConfigItem> _allColumns = [];
	private bool _suppressCollectionSync;
	private bool _suppressItemPropagation;

	public override DialogWindowParameter DialogWindowParameter => DialogWindowParameter.Resizable;

	public ObservableCollection<ColumnConfigItem> DisplayedColumns { get; } = [];

	public string SearchText {
		get => GetValue<string>() ?? string.Empty;
		set {
			if (SetValue(value)) {
				RaisePropertyChanged(nameof(HasSearchText));
				RaisePropertyChanged(nameof(CanDragReorder));
				RebuildDisplayedColumns();
			}
		}
	}

	public bool HasSearchText => !string.IsNullOrWhiteSpace(SearchText);

	public bool CanDragReorder => !HasSearchText;

	public bool? HeaderCheckState {
		get => GetValue<bool?>();
		private set => SetValue(value);
	}

	public string SummaryText {
		get => GetValue<string>() ?? string.Empty;
		private set => SetValue(value);
	}

	public override void OnWindowInitialized(Window window) {
		base.OnWindowInitialized(window);
		window.Width = 620;
		window.Height = 540;
		window.MinWidth = 480;
		window.MinHeight = 380;
	}

	protected override void OnInitialized() {
		base.OnInitialized();

		DialogTitle = L.Get("Dialog_ManageColumns");
		DisplayedColumns.CollectionChanged += DisplayedColumns_CollectionChanged;

		TableModel model = Parameter.TableModel;
		ITableData table = model.Data;
		IReadOnlyList<int> currentMap = model.CurrentColumnMap;

		foreach (int index in currentMap) {
			_allColumns.Add(CreateItem(model, table, index, isVisible: true));
		}

		HashSet<int> visibleSet = [.. currentMap];
		for (int i = 0; i < table.ColumnCount; i++) {
			if (!visibleSet.Contains(i)) {
				_allColumns.Add(CreateItem(model, table, i, isVisible: false));
			}
		}

		RefreshDisplayOrders();
		RebuildDisplayedColumns();
	}

	private ColumnConfigItem CreateItem(TableModel model, ITableData table, int dataCol, bool isVisible) {
		ColumnTextAlignment inferred = model.InferDefaultColumnAlignment(dataCol);
		bool hasOverride = model.HasColumnAlignmentOverride(dataCol);
		ColumnTextAlignment effective = model.GetEffectiveColumnAlignment(dataCol);
		return new ColumnConfigItem(
			dataCol,
			table.GetColumnName(dataCol),
			inferred,
			effective,
			hasOverride,
			isVisible,
			OnItemCheckedChanged,
			OnItemAlignmentChanged
		);
	}

	private void DisplayedColumns_CollectionChanged(object? sender, NotifyCollectionChangedEventArgs e) {
		if (_suppressCollectionSync || HasSearchText) {
			return;
		}
		if (DisplayedColumns.Count == _allColumns.Count) {
			_allColumns.Clear();
			_allColumns.AddRange(DisplayedColumns);
			RefreshDisplayOrders();
		}
	}

	private void RefreshDisplayOrders() {
		for (int i = 0; i < _allColumns.Count; i++) {
			_allColumns[i].DisplayOrder = i + 1;
		}
	}

	private void RebuildDisplayedColumns() {
		_suppressCollectionSync = true;
		try {
			DisplayedColumns.Clear();
			string filter = SearchText.Trim();
			for (int i = 0; i < _allColumns.Count; i++) {
				ColumnConfigItem item = _allColumns[i];
				if (filter.Length == 0
					|| item.Name.Contains(filter, StringComparison.OrdinalIgnoreCase)
					|| item.DisplayOrder.ToString().Contains(filter, StringComparison.Ordinal)) {
					DisplayedColumns.Add(item);
				} else {
					item.IsSelected = false;
				}
			}
		} finally {
			_suppressCollectionSync = false;
		}
		RefreshSummaryAndHeaderState();
	}

	private void OnItemCheckedChanged(ColumnConfigItem source, bool newValue) {
		if (_suppressItemPropagation) {
			return;
		}

		if (source.IsSelected) {
			List<ColumnConfigItem> selected = GetSelectedDisplayedItems();
			if (selected.Count > 1) {
				_suppressItemPropagation = true;
				try {
					for (int i = 0; i < selected.Count; i++) {
						selected[i].IsChecked = newValue;
					}
				} finally {
					_suppressItemPropagation = false;
				}
			}
		}
		RefreshSummaryAndHeaderState();
	}

	private void OnItemAlignmentChanged(ColumnConfigItem source, ColumnTextAlignment newAlignment) {
		if (_suppressItemPropagation) {
			return;
		}

		source.HasCustomAlignment = true;
		if (source.IsSelected) {
			List<ColumnConfigItem> selected = GetSelectedDisplayedItems();
			if (selected.Count > 1) {
				_suppressItemPropagation = true;
				try {
					for (int i = 0; i < selected.Count; i++) {
						selected[i].Alignment = newAlignment;
						selected[i].HasCustomAlignment = true;
					}
				} finally {
					_suppressItemPropagation = false;
				}
			}
		}
	}

	public void NotifySelectionChanged() {
		RefreshSummaryAndHeaderState();
		CommandManager.InvalidateRequerySuggested();
	}

	private void RefreshSummaryAndHeaderState() {
		int total = _allColumns.Count;
		int shownCount = 0;
		for (int i = 0; i < total; i++) {
			if (_allColumns[i].IsChecked) {
				shownCount++;
			}
		}

		int displayedTotal = DisplayedColumns.Count;
		int displayedChecked = 0;
		int selectedCount = 0;
		for (int i = 0; i < displayedTotal; i++) {
			if (DisplayedColumns[i].IsChecked) {
				displayedChecked++;
			}
			if (DisplayedColumns[i].IsSelected) {
				selectedCount++;
			}
		}

		if (displayedTotal == 0 || displayedChecked == 0) {
			HeaderCheckState = false;
		} else if (displayedChecked == displayedTotal) {
			HeaderCheckState = true;
		} else {
			HeaderCheckState = null;
		}

		SummaryText = L.Format("Columns_Summary", shownCount, total, selectedCount);
	}

	private List<ColumnConfigItem> GetSelectedDisplayedItems() {
		List<ColumnConfigItem> selected = [];
		for (int i = 0; i < DisplayedColumns.Count; i++) {
			if (DisplayedColumns[i].IsSelected) {
				selected.Add(DisplayedColumns[i]);
			}
		}
		return selected;
	}

	private bool HasSelectedItems() {
		for (int i = 0; i < DisplayedColumns.Count; i++) {
			if (DisplayedColumns[i].IsSelected) {
				return true;
			}
		}
		return false;
	}

	public void ToggleAllDisplayedVisibility() {
		if (DisplayedColumns.Count == 0) {
			return;
		}
		bool target = HeaderCheckState != true;
		_suppressItemPropagation = true;
		try {
			for (int i = 0; i < DisplayedColumns.Count; i++) {
				DisplayedColumns[i].IsChecked = target;
			}
		} finally {
			_suppressItemPropagation = false;
		}
		RefreshSummaryAndHeaderState();
	}

	public void ToggleSelectedVisibilityBySpace() {
		List<ColumnConfigItem> selected = GetSelectedDisplayedItems();
		if (selected.Count == 0) {
			return;
		}
		bool anyUnchecked = false;
		for (int i = 0; i < selected.Count; i++) {
			if (!selected[i].IsChecked) {
				anyUnchecked = true;
				break;
			}
		}
		SetVisibilityForItems(selected, anyUnchecked);
	}

	private void SetVisibilityForItems(List<ColumnConfigItem> targets, bool visible) {
		if (targets.Count == 0) {
			return;
		}
		_suppressItemPropagation = true;
		try {
			for (int i = 0; i < targets.Count; i++) {
				targets[i].IsChecked = visible;
			}
		} finally {
			_suppressItemPropagation = false;
		}
		RefreshSummaryAndHeaderState();
	}

	private void ApplyBatchAlignment(ColumnTextAlignment? alignment) {
		List<ColumnConfigItem> selected = GetSelectedDisplayedItems();
		if (selected.Count == 0) {
			return;
		}
		_suppressItemPropagation = true;
		try {
			for (int i = 0; i < selected.Count; i++) {
				if (alignment is ColumnTextAlignment target) {
					selected[i].Alignment = target;
					selected[i].HasCustomAlignment = true;
				} else {
					selected[i].Alignment = selected[i].DefaultAlignment;
					selected[i].HasCustomAlignment = false;
				}
			}
		} finally {
			_suppressItemPropagation = false;
		}
	}

	private DelegateCommand? clearSearchCommand;
	public IDelegateCommand ClearSearchCommand => clearSearchCommand ??= new(() => SearchText = string.Empty);

	private DelegateCommand? batchShowCommand;
	public IDelegateCommand BatchShowCommand => batchShowCommand ??= new(() => SetVisibilityForItems(GetSelectedDisplayedItems(), true), HasSelectedItems);

	private DelegateCommand? batchHideCommand;
	public IDelegateCommand BatchHideCommand => batchHideCommand ??= new(() => SetVisibilityForItems(GetSelectedDisplayedItems(), false), HasSelectedItems);

	private DelegateCommand? batchShowOnlyCommand;
	public IDelegateCommand BatchShowOnlyCommand => batchShowOnlyCommand ??= new(BatchShowOnly, HasSelectedItems);
	private void BatchShowOnly() {
		HashSet<ColumnConfigItem> selectedSet = [.. GetSelectedDisplayedItems()];
		if (selectedSet.Count == 0) {
			return;
		}
		_suppressItemPropagation = true;
		try {
			for (int i = 0; i < _allColumns.Count; i++) {
				ColumnConfigItem item = _allColumns[i];
				item.IsChecked = selectedSet.Contains(item);
			}
		} finally {
			_suppressItemPropagation = false;
		}
		RefreshSummaryAndHeaderState();
	}

	private DelegateCommand? batchInvertCommand;
	public IDelegateCommand BatchInvertCommand => batchInvertCommand ??= new(BatchInvert, HasSelectedItems);
	private void BatchInvert() {
		List<ColumnConfigItem> selected = GetSelectedDisplayedItems();
		_suppressItemPropagation = true;
		try {
			for (int i = 0; i < selected.Count; i++) {
				selected[i].IsChecked = !selected[i].IsChecked;
			}
		} finally {
			_suppressItemPropagation = false;
		}
		RefreshSummaryAndHeaderState();
	}

	private DelegateCommand? alignLeftCommand;
	public IDelegateCommand AlignLeftCommand => alignLeftCommand ??= new(() => ApplyBatchAlignment(ColumnTextAlignment.Left), HasSelectedItems);

	private DelegateCommand? alignCenterCommand;
	public IDelegateCommand AlignCenterCommand => alignCenterCommand ??= new(() => ApplyBatchAlignment(ColumnTextAlignment.Center), HasSelectedItems);

	private DelegateCommand? alignRightCommand;
	public IDelegateCommand AlignRightCommand => alignRightCommand ??= new(() => ApplyBatchAlignment(ColumnTextAlignment.Right), HasSelectedItems);

	private DelegateCommand? alignResetCommand;
	public IDelegateCommand AlignResetCommand => alignResetCommand ??= new(() => ApplyBatchAlignment(null), HasSelectedItems);

	private DelegateCommand? moveTopCommand;
	public IDelegateCommand MoveTopCommand => moveTopCommand ??= new(MoveSelectedToTop, HasSelectedItems);
	private void MoveSelectedToTop() {
		HashSet<ColumnConfigItem> selectedSet = [.. GetSelectedDisplayedItems()];
		if (selectedSet.Count == 0) {
			return;
		}
		List<ColumnConfigItem> orderedSelected = [];
		List<ColumnConfigItem> others = [];
		for (int i = 0; i < _allColumns.Count; i++) {
			if (selectedSet.Contains(_allColumns[i])) {
				orderedSelected.Add(_allColumns[i]);
			} else {
				others.Add(_allColumns[i]);
			}
		}
		_allColumns.Clear();
		_allColumns.AddRange(orderedSelected);
		_allColumns.AddRange(others);
		RefreshDisplayOrders();
		RebuildDisplayedColumns();
	}

	private DelegateCommand? moveBottomCommand;
	public IDelegateCommand MoveBottomCommand => moveBottomCommand ??= new(MoveSelectedToBottom, HasSelectedItems);
	private void MoveSelectedToBottom() {
		HashSet<ColumnConfigItem> selectedSet = [.. GetSelectedDisplayedItems()];
		if (selectedSet.Count == 0) {
			return;
		}
		List<ColumnConfigItem> others = [];
		List<ColumnConfigItem> orderedSelected = [];
		for (int i = 0; i < _allColumns.Count; i++) {
			if (selectedSet.Contains(_allColumns[i])) {
				orderedSelected.Add(_allColumns[i]);
			} else {
				others.Add(_allColumns[i]);
			}
		}
		_allColumns.Clear();
		_allColumns.AddRange(others);
		_allColumns.AddRange(orderedSelected);
		RefreshDisplayOrders();
		RebuildDisplayedColumns();
	}

	private DelegateCommand? moveUpCommand;
	public IDelegateCommand MoveUpCommand => moveUpCommand ??= new(MoveSelectedUp, HasSelectedItems);
	private void MoveSelectedUp() {
		HashSet<ColumnConfigItem> selectedSet = [.. GetSelectedDisplayedItems()];
		bool moved = false;
		for (int i = 1; i < _allColumns.Count; i++) {
			if (selectedSet.Contains(_allColumns[i]) && !selectedSet.Contains(_allColumns[i - 1])) {
				(_allColumns[i - 1], _allColumns[i]) = (_allColumns[i], _allColumns[i - 1]);
				moved = true;
			}
		}
		if (moved) {
			RefreshDisplayOrders();
			RebuildDisplayedColumns();
		}
	}

	private DelegateCommand? moveDownCommand;
	public IDelegateCommand MoveDownCommand => moveDownCommand ??= new(MoveSelectedDown, HasSelectedItems);
	private void MoveSelectedDown() {
		HashSet<ColumnConfigItem> selectedSet = [.. GetSelectedDisplayedItems()];
		bool moved = false;
		for (int i = _allColumns.Count - 2; i >= 0; i--) {
			if (selectedSet.Contains(_allColumns[i]) && !selectedSet.Contains(_allColumns[i + 1])) {
				(_allColumns[i + 1], _allColumns[i]) = (_allColumns[i], _allColumns[i + 1]);
				moved = true;
			}
		}
		if (moved) {
			RefreshDisplayOrders();
			RebuildDisplayedColumns();
		}
	}

	private DelegateCommand? resetOrderCommand;
	public IDelegateCommand ResetOrderCommand => resetOrderCommand ??= new(ResetOrder);
	private void ResetOrder() {
		if (!AppMessageBox.ShowOkCancelWarning(L.Get("Confirm_ResetColumnOrder"))) {
			return;
		}
		_allColumns.Sort(static (a, b) => a.DataIndex.CompareTo(b.DataIndex));
		RefreshDisplayOrders();
		RebuildDisplayedColumns();
	}

	private DelegateCommand? resetAllCommand;
	public IDelegateCommand ResetAllCommand => resetAllCommand ??= new(ResetAll);
	private void ResetAll() {
		if (!AppMessageBox.ShowOkCancelWarning(L.Get("Confirm_ResetColumnsAll"))) {
			return;
		}
		_allColumns.Sort(static (a, b) => a.DataIndex.CompareTo(b.DataIndex));
		_suppressItemPropagation = true;
		try {
			for (int i = 0; i < _allColumns.Count; i++) {
				ColumnConfigItem item = _allColumns[i];
				item.IsChecked = true;
				item.Alignment = item.DefaultAlignment;
				item.HasCustomAlignment = false;
			}
		} finally {
			_suppressItemPropagation = false;
		}
		RefreshDisplayOrders();
		RebuildDisplayedColumns();
	}

	protected override bool Validate(out string message) {
		for (int i = 0; i < _allColumns.Count; i++) {
			if (_allColumns[i].IsChecked) {
				return base.Validate(out message);
			}
		}
		message = L.Get("Columns_NeedAtLeastOne");
		return false;
	}

	protected override bool OnConfirmed() {
		List<int> visible = new(_allColumns.Count);
		Dictionary<int, ColumnTextAlignment> overrides = [];
		for (int i = 0; i < _allColumns.Count; i++) {
			ColumnConfigItem item = _allColumns[i];
			if (item.IsChecked) {
				visible.Add(item.DataIndex);
			}
			if (item.HasCustomAlignment || item.Alignment != item.DefaultAlignment) {
				overrides[item.DataIndex] = item.Alignment;
			}
		}

		Parameter.VisibleColumns = visible;
		Parameter.AlignmentOverrides = overrides;
		return base.OnConfirmed();
	}
}

public sealed class ColumnConfigItem : BindableBase {
	private readonly Action<ColumnConfigItem, bool> _onCheckedChanged;
	private readonly Action<ColumnConfigItem, ColumnTextAlignment> _onAlignmentChanged;

	public int DataIndex { get; }
	public string Name { get; }
	public ColumnTextAlignment DefaultAlignment { get; }
	public bool HasCustomAlignment { get; set; }

	public int DisplayOrder {
		get => GetValue<int>();
		set => SetValue(value);
	}

	public bool IsSelected {
		get => GetValue<bool>();
		set => SetValue(value);
	}

	public bool IsChecked {
		get => GetValue<bool>();
		set {
			if (SetValue(value)) {
				_onCheckedChanged(this, value);
			}
		}
	}

	public ColumnTextAlignment Alignment {
		get => GetValue<ColumnTextAlignment>();
		set {
			if (SetValue(value)) {
				_onAlignmentChanged(this, value);
			}
		}
	}

	internal ColumnConfigItem(
		int dataIndex,
		string name,
		ColumnTextAlignment defaultAlignment,
		ColumnTextAlignment effectiveAlignment,
		bool hasCustomAlignment,
		bool isChecked,
		Action<ColumnConfigItem, bool> onCheckedChanged,
		Action<ColumnConfigItem, ColumnTextAlignment> onAlignmentChanged
	) {
		DataIndex = dataIndex;
		Name = name;
		DefaultAlignment = defaultAlignment;
		HasCustomAlignment = hasCustomAlignment;
		_onCheckedChanged = onCheckedChanged;
		_onAlignmentChanged = onAlignmentChanged;
		_ = SetValue(isChecked, nameof(IsChecked));
		_ = SetValue(effectiveAlignment, nameof(Alignment));
	}
}
