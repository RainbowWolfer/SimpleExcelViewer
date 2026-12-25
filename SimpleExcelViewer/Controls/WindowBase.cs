using SimpleExcelViewer.Services;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace SimpleExcelViewer.Controls;

public class WindowBase : Window {
	private static readonly ImageSource SharedAppIcon = LoadMultiFrameIcon();

	public WindowBase() {
		Icon = SharedAppIcon;
		SetResourceReference(BackgroundProperty, "Brush.Surface");
		SetResourceReference(ForegroundProperty, "Brush.Text.Primary");
	}

	private static ImageSource LoadMultiFrameIcon() {
		BitmapFrame frame = BitmapFrame.Create(
			new Uri("pack://application:,,,/Icon.ico", UriKind.Absolute),
			BitmapCreateOptions.PreservePixelFormat,
			BitmapCacheOption.OnLoad
		);
		frame.Freeze();
		return frame;
	}

	protected override void OnSourceInitialized(EventArgs e) {
		base.OnSourceInitialized(e);
		ThemeManager.ApplyWindowImmersiveDarkMode(this);
	}
}
