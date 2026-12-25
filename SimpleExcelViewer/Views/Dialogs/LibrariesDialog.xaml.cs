using SimpleExcelViewer.ViewModels;
using System.Collections.ObjectModel;
using System.Windows.Controls;

namespace SimpleExcelViewer.Views.Dialogs;

public partial class LibrariesDialog : UserControl {
	public LibrariesDialog() {
		InitializeComponent();
	}
}

internal class LibrariesDialogViewModel : DialogViewModelOk<object> {
	public ObservableCollection<LibraryRecord> LibraryRecords { get; } = [];

	protected override void OnInitialized() {
		base.OnInitialized();
		DialogTitle = Localization.L.Get("Dialog_Libraries");

		foreach (LibraryRecord item in GetLibraryRecords()) {
			LibraryRecords.Add(item);
		}
	}

	private static IEnumerable<LibraryRecord> GetLibraryRecords() {
		yield return new LibraryRecord("ExcelDataReader", "v3.9.0", "https://www.nuget.org/packages/ExcelDataReader");
		yield return new LibraryRecord("ExcelNumberFormat", "v1.2.0", "https://www.nuget.org/packages/ExcelNumberFormat");
		yield return new LibraryRecord("FastWpfGrid", "v1.3.3 (ReadOnly)", "https://github.com/janproch/fastwpfgrid");
		yield return new LibraryRecord("gong-wpf-dragdrop", "v4.0.0", "https://www.nuget.org/packages/gong-wpf-dragdrop");
		yield return new LibraryRecord("RW.Base.WPF / RW.Common", "v1.0.56", "https://github.com/RainbowWolfer");
		yield return new LibraryRecord("RW.Icons", "v2.0.0", "https://github.com/RainbowWolfer");
		yield return new LibraryRecord("Autofac", "v9.1.0", "https://www.nuget.org/packages/Autofac");
		yield return new LibraryRecord("DevExpressMvvm", "v24.1.6", "https://www.nuget.org/packages/DevExpressMvvm");
		yield return new LibraryRecord("Newtonsoft.Json", "v13.0.7", "https://www.nuget.org/packages/Newtonsoft.Json");
	}
}

public record class LibraryRecord(string Name, string Version, string Link);