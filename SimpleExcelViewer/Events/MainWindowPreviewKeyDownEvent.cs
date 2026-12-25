using System.Windows.Input;

namespace SimpleExcelViewer.Events;

internal static class AppEvents {
	public static event Action<KeyEventArgs>? MainWindowPreviewKeyDown;
	public static event Action? AppClosing;

	public static void RaiseMainWindowPreviewKeyDown(KeyEventArgs args) {
		MainWindowPreviewKeyDown?.Invoke(args);
	}

	public static void RaiseAppClosing() {
		AppClosing?.Invoke();
	}
}
