using RW.Common.Helpers;
using SimpleExcelViewer.Mvvm;
using SimpleExcelViewer.Views.Dialogs;

namespace SimpleExcelViewer.ViewModels;

public class RegexConfigItem : BindableBase {
	public ColorEditItem BackColor { get; } = new() {
		R = RandomHelper.GetRandomBytes(1)[0],
		G = RandomHelper.GetRandomBytes(1)[0],
		B = RandomHelper.GetRandomBytes(1)[0],
	};

	public ColorEditItem TextColor { get; } = new() {
		R = RandomHelper.GetRandomBytes(1)[0],
		G = RandomHelper.GetRandomBytes(1)[0],
		B = RandomHelper.GetRandomBytes(1)[0],
	};

	public bool EnableBackColor {
		get => GetValue<bool>();
		set => SetValue(value);
	}

	public bool EnableTextColor {
		get => GetValue<bool>();
		set => SetValue(value);
	}

	public string Regex {
		get => GetValue<string>() ?? string.Empty;
		set {
			if (SetValue(value)) {
				RaisePropertyChanged(nameof(IsRegexInvalid));
			}
		}
	}

	public bool IsRegexInvalid => !ConfigHighlightDialogViewModel.IsValidRegexPattern(Regex);
}
