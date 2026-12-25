using DevExpress.Mvvm;
using DevExpress.Mvvm.UI;
using System.Windows;

namespace SimpleExcelViewer.ViewModelServices;

public interface ICurrentWindowServiceEx : ICurrentWindowService {
	Window? GetWindow();
}

public sealed class CurrentWindowServiceEx : CurrentWindowService, ICurrentWindowServiceEx {
	public Window? GetWindow() => ActualWindow ?? Window;
}
