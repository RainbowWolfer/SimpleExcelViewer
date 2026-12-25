using MapsterMapper;
using RW.Base.WPF.Extensions;
using SimpleExcelViewer.Enums;
using SimpleExcelViewer.Localization;
using SimpleExcelViewer.Services;
using SimpleExcelViewer.ViewModels;
using System.Windows.Controls;

namespace SimpleExcelViewer.Views.Dialogs;

public partial class AppSettingsDialog : UserControl {
	public AppSettingsDialog() {
		InitializeComponent();
	}
}

public record class AppSettingsDialogParameter();

internal class AppSettingsDialogViewModel(
	IAppSettingsService appSettingsService,
	IMapper mapper
) : DialogViewModelOkCancel<AppSettingsDialogParameter> {
	public static IReadOnlyList<AppLanguage> Languages { get; } = [AppLanguage.System, AppLanguage.English, AppLanguage.ChineseSimplified];
	public static IReadOnlyList<AppTheme> Themes { get; } = [AppTheme.System, AppTheme.Light, AppTheme.Dark];

	private AppLanguage _originalLanguage;
	private AppTheme _originalTheme;
	private bool _saved;

	public AppSettingsModel Model {
		get => GetProperty(() => Model);
		set => SetProperty(() => Model, value);
	}

	/// <summary>语言下拉框即时预览热切换，点取消时恢复原语言。</summary>
	public AppLanguage SelectedLanguage {
		get => GetProperty(() => SelectedLanguage);
		set {
			if (SetProperty(() => SelectedLanguage, value)) {
				Model.AppLanguage = value;
				LocalizationManager.Instance.SetLanguage(value);
				DialogTitle = L.Get("Dialog_Settings");
				RefreshLocalizedCommands();
			}
		}
	}

	/// <summary>主题下拉框即时预览热切换，点取消时恢复原主题。</summary>
	public AppTheme SelectedTheme {
		get => GetProperty(() => SelectedTheme);
		set {
			if (SetProperty(() => SelectedTheme, value)) {
				Model.AppTheme = value;
				ThemeManager.Instance.SetTheme(value);
			}
		}
	}

	protected override void OnInitialized() {
		base.OnInitialized();
		DialogTitle = L.Get("Dialog_Settings");
		Model = mapper.Map<AppSettingsModel>(appSettingsService.Model);
		_originalLanguage = Enum.IsDefined(Model.AppLanguage) ? Model.AppLanguage : AppLanguage.System;
		_originalTheme = Enum.IsDefined(Model.AppTheme) ? Model.AppTheme : AppTheme.System;
		SetProperty(() => SelectedLanguage, _originalLanguage);
		SetProperty(() => SelectedTheme, _originalTheme);
	}

	protected override bool OnConfirmed() {
		try {
			mapper.Map(Model, appSettingsService.Model);
			appSettingsService.SaveSettings();
			LocalizationManager.Instance.SetLanguage(Model.AppLanguage);
			ThemeManager.Instance.SetTheme(Model.AppTheme);
			_saved = true;
			return true;
		} catch (Exception ex) {
			DebugLog.LogHandledException(ex, nameof(AppSettingsDialogViewModel));
			MessageBoxService.ShowError(L.Get("Error_SaveSettings"), ex);
			return false;
		}
	}

	public override void OnWindowClosed() {
		base.OnWindowClosed();
		if (!_saved) {
			if (LocalizationManager.Instance.Language != _originalLanguage) {
				LocalizationManager.Instance.SetLanguage(_originalLanguage);
			}
			if (ThemeManager.Instance.Theme != _originalTheme) {
				ThemeManager.Instance.SetTheme(_originalTheme);
			}
		}
	}
}
