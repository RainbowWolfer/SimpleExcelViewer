using RW.Common;
using SimpleExcelViewer.Mvvm;

namespace SimpleExcelViewer.Services;

public interface IAppStatusService {
	event TypedEventHandler<IAppStatusService, EventArgs>? OnFullScreenChanged;
	bool FullScreen { get; set; }
}

internal sealed class AppStatusService : BindableBase, IAppStatusService {
	public static AppStatusService Instance { get; } = new();

	public event TypedEventHandler<IAppStatusService, EventArgs>? OnFullScreenChanged;

	public bool FullScreen {
		get => GetValue<bool>();
		set {
			if (SetValue(value)) {
				OnFullScreenChanged?.Invoke(this, EventArgs.Empty);
			}
		}
	}

	private AppStatusService() {
		FullScreen = false;
	}
}
