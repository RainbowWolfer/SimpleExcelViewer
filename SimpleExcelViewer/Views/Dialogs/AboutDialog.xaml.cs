using RW.Common.WPF.Helpers;
using SimpleExcelViewer.Configs;
using SimpleExcelViewer.Localization;
using SimpleExcelViewer.ViewModels;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.InteropServices;
using System.Windows.Controls;

namespace SimpleExcelViewer.Views.Dialogs;

public partial class AboutDialog : UserControl {
	public AboutDialog() {
		InitializeComponent();
		DataContext = new AboutDialogViewModel();
	}
}

public record class AboutDialogParameter;

internal class AboutDialogViewModel : DialogViewModelOk<AboutDialogParameter> {
	public AppManagerEx AppManager { get; } = AppManagerEx.Instance;

	public string AdministratorStatus {
		get => GetValue<string>() ?? string.Empty;
		private set => SetValue(value);
	}

	public string ProcessArchitecture { get; } = RuntimeInformation.ProcessArchitecture.ToString();
	public string OSArchitecture { get; } = RuntimeInformation.OSArchitecture.ToString();
	public string DeploymentMode { get; } = CheckDeploymentMode();
	public string FrameworkVersion { get; } = RuntimeInformation.FrameworkDescription;
	public string OSDescription { get; } = RuntimeInformation.OSDescription;

	protected override void OnInitialized() {
		base.OnInitialized();
		DialogTitle = L.Get("Dialog_About");
		AdministratorStatus = L.Get(SystemHelper.IsAdministratorSafe ? "Common_Yes" : "Common_No");
	}

	/// <summary>
	/// 判断程序的部署模式 (独立部署还是框架依赖)
	/// </summary>
	[UnconditionalSuppressMessage("SingleFile", "IL3000:Avoid accessing Assembly file path when publishing as a single file",
		Justification = "Empty Assembly.Location is intentionally checked to detect single-file deployment.")]
	private static string CheckDeploymentMode() {
		string assemblyLocation = typeof(object).Assembly.Location;

		if (string.IsNullOrEmpty(assemblyLocation)) {
			return "Single-File";
		}

		string appDirectory = AppContext.BaseDirectory;

		if (assemblyLocation.StartsWith(appDirectory, StringComparison.OrdinalIgnoreCase)) {
			return "Self-Contained";
		} else {
			return "Framework-Dependent";
		}
	}
}
