using SimpleExcelViewer.ViewModels;
using System.Windows.Controls;

namespace SimpleExcelViewer.Views.Dialogs;


public partial class SourceCodeDialog : UserControl {
	public SourceCodeDialog() {
		InitializeComponent();
		DataContext = new SourceCodeDialogViewModel();
	}
}

internal class SourceCodeDialogViewModel() : DialogViewModelOk<object> {
	protected override void OnInitialized() {
		base.OnInitialized();

		DialogTitle = Localization.L.Get("Dialog_SourceCode");

	}
}