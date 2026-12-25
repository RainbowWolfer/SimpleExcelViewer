using SimpleExcelViewer.Services;
using System.Windows;
using System.Windows.Media.Imaging;

namespace SimpleExcelViewer.Controls;

public class WindowBase : Window {
	public WindowBase() {
		Icon = new BitmapImage(new Uri("pack://application:,,,/Icon.png"));
		SetResourceReference(BackgroundProperty, "Brush.Surface");
		SetResourceReference(ForegroundProperty, "Brush.Text.Primary");
	}

	protected override void OnSourceInitialized(EventArgs e) {
		base.OnSourceInitialized(e);
		ThemeManager.ApplyWindowImmersiveDarkMode(this);
	}
}
