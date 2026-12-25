using DevExpress.Mvvm;
using RW.Common;

namespace SimpleExcelViewer.Services;

public interface IAppStatusService {
	event TypedEventHandler<IAppStatusService, EventArgs>? OnFullScreenChanged;
	bool FullScreen { get; set; }
}

internal sealed class AppStatusService : BindableBase, IAppStatusService {
	public static AppStatusService Instance { get; } = new();

	public event TypedEventHandler<IAppStatusService, EventArgs>? OnFullScreenChanged;

	public bool FullScreen {
		get => GetProperty(() => FullScreen);
		set {
			if (SetProperty(() => FullScreen, value)) {
				OnFullScreenChanged?.Invoke(this, EventArgs.Empty);
			}
		}
	}

	private AppStatusService() {
		FullScreen = false;
	}
}
