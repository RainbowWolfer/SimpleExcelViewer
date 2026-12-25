using DevExpress.Mvvm;
using DevExpress.Mvvm.UI;
using System.Windows.Threading;

namespace SimpleExcelViewer.ViewModelServices;

public interface IDispatcherServiceEx : IDispatcherService {
	Dispatcher Dispatcher { get; }
}

public sealed class DispatcherServiceEx : DispatcherService, IDispatcherServiceEx;
