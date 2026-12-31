using RW.Common.Helpers;
using RW.Common.WPF.Helpers;
using SimpleExcelViewer.Localization;
using SimpleExcelViewer.Mvvm;
using SimpleExcelViewer.Services;
using SimpleExcelViewer.ViewModels;
using SimpleExcelViewer.ViewModelServices;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace SimpleExcelViewer.Views.Dialogs;

public partial class ConfigHighlightDialog : UserControl {
	public ConfigHighlightDialog() {
		InitializeComponent();
		HelpPopup.CustomPopupPlacementCallback = PlaceHelpPopupBelowRightAligned;
		DataContext = new ConfigHighlightDialogViewModel();
	}

	private static CustomPopupPlacement[] PlaceHelpPopupBelowRightAligned(Size popupSize, Size targetSize, Point offset) {
		double verticalGap = Math.Max(4.0, Math.Round(targetSize.Height * (4.0 / 30.0)));
		Point rightAligned = new(targetSize.Width - popupSize.Width, targetSize.Height + verticalGap);
		Point leftAligned = new(0, targetSize.Height + verticalGap);
		return [
			new CustomPopupPlacement(rightAligned, PopupPrimaryAxis.Horizontal),
			new CustomPopupPlacement(leftAligned, PopupPrimaryAxis.Horizontal),
		];
	}
}

internal class ConfigHighlightDialogViewModel : DialogViewModelOkCancel<object> {
	private readonly IRegexConfigService regexConfigService = RegexConfigService.Instance;

	public override DialogWindowParameter DialogWindowParameter => DialogWindowParameter.Resizable;

	public ObservableCollection<RegexConfigItem> RegexConfigItems { get; } = [];

	public override void OnWindowInitialized(Window window) {
		base.OnWindowInitialized(window);
		window.Width = 780;
		window.Height = 460;
		window.MinWidth = 560;
		window.MinHeight = 320;
	}


	protected override void OnInitialized() {
		base.OnInitialized();
		DialogTitle = Localization.L.Get("Dialog_Highlight");

		IEnumerable<RegexConfigItem> items = regexConfigService.GetRegexConfigItems();
		foreach (RegexConfigItem item in items) {
			RegexConfigItems.Add(item);
		}

		RegexConfigItems.CollectionChanged += RegexConfigItems_CollectionChanged;
	}

	private void RegexConfigItems_CollectionChanged(object? sender, NotifyCollectionChangedEventArgs e) {
		RaisePropertyChanged(nameof(RegexConfigItems));
	}

	protected override bool Validate(out string message) {
		for (int i = 0; i < RegexConfigItems.Count; i++) {
			RegexConfigItem item = RegexConfigItems[i];
			if (!IsValidRegexPattern(item.Regex)) {
				message = Localization.L.Format("Highlight_InvalidRegex", i + 1);
				return false;
			}
		}
		return base.Validate(out message);
	}

	protected override bool OnConfirmed() {
		regexConfigService.SaveRegexConfigItems(RegexConfigItems);
		return base.OnConfirmed();
	}

	public static bool IsValidRegexPattern(string pattern) {
		if (pattern.IsBlank()) {
			return true;
		}

		try {
			// 尝试实例化 Regex 对象。如果 pattern 语法有误，底层会直接抛出 ArgumentException
			Regex tempRegex = new(pattern);
			return true;
		} catch (Exception) {
			// 捕获到 ArgumentException 说明正则语法错误（比如括号不匹配、转义错误等）
			return false;
		}
	}


	private DelegateCommand? addCommand;
	public IDelegateCommand AddCommand => addCommand ??= new(Add);
	private void Add() {
		RegexConfigItem item = new() {
			EnableBackColor = true,
			EnableTextColor = true,
		};

		item.TextColor.Color = ColorHelper.GetContrastColor(item.BackColor.Color);

		RegexConfigItems.Add(item);
	}



	private DelegateCommand<RegexConfigItem>? removeCommand;
	public IDelegateCommand RemoveCommand => removeCommand ??= new(Remove, CanRemove);
	private void Remove(RegexConfigItem? item) {
		if (item is null) {
			return;
		}
		string message;
		if (item.Regex.IsNotBlank()) {
			string displayRegex = item.Regex.Length > 80 ? $"{item.Regex[..80]}..." : item.Regex;
			message = L.Format("Confirm_RemoveHighlightRule", displayRegex);
		} else {
			int index = RegexConfigItems.IndexOf(item) + 1;
			message = L.Format("Confirm_RemoveHighlightRuleIndex", index > 0 ? index : 1);
		}
		if (AppMessageBox.ShowOkCancelWarning(message)) {
			RegexConfigItems.Remove(item);
		}
	}
	private bool CanRemove(RegexConfigItem? item) => item is not null;


}
