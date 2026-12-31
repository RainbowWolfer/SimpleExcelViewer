using RW.Icons;
using SimpleExcelViewer.Controls;
using SimpleExcelViewer.Localization;
using System.Windows;
using System.Windows.Controls;

namespace SimpleExcelViewer.ViewModelServices;

internal static class AppMessageBox {
	public static void ShowInformation(string content, Window? owner = null) {
		_ = Show(content, AppConfig.DisplayAppName, MessageBoxButton.OK, MessageBoxImage.Information, MessageBoxResult.OK, owner);
	}

	public static void ShowWarning(string content, Window? owner = null) {
		_ = Show(content, AppConfig.DisplayAppName, MessageBoxButton.OK, MessageBoxImage.Warning, MessageBoxResult.OK, owner);
	}

	public static void ShowError(string content, Exception? exception = null, Window? owner = null) {
		string fullText = exception is null ? content : $"{content}\n{exception.Message}";
		_ = Show(fullText, AppConfig.DisplayAppName, MessageBoxButton.OK, MessageBoxImage.Error, MessageBoxResult.OK, owner);
	}

	public static bool ShowYesNoQuestion(string content, Window? owner = null) {
		return Show(content, AppConfig.DisplayAppName, MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No, owner) == MessageBoxResult.Yes;
	}

	public static bool ShowOkCancelQuestion(string content, Window? owner = null) {
		return Show(content, AppConfig.DisplayAppName, MessageBoxButton.OKCancel, MessageBoxImage.Question, MessageBoxResult.OK, owner) == MessageBoxResult.OK;
	}

	public static bool ShowOkCancelWarning(string content, Window? owner = null) {
		return Show(content, AppConfig.DisplayAppName, MessageBoxButton.OKCancel, MessageBoxImage.Warning, MessageBoxResult.Cancel, owner) == MessageBoxResult.OK;
	}

	public static MessageBoxResult Show(
		string messageBoxText,
		string? caption,
		MessageBoxButton button,
		MessageBoxImage icon,
		MessageBoxResult defaultResult = MessageBoxResult.OK,
		Window? owner = null
	) {
		string resolvedTitle = string.IsNullOrWhiteSpace(caption) ? AppConfig.DisplayAppName : caption;
		if (Application.Current is null) {
			return defaultResult;
		}
		if (!Application.Current.Dispatcher.CheckAccess()) {
			return MessageBox.Show(messageBoxText, resolvedTitle, button, icon, defaultResult);
		}

		Window? resolvedOwner = owner ?? DialogService.ResolveActiveOwnerWindow();
		if (resolvedOwner is not null && !resolvedOwner.IsLoaded) {
			resolvedOwner = null;
		}

		WindowBase dialog = new() {
			Title = resolvedTitle,
			Owner = resolvedOwner,
			WindowStartupLocation = resolvedOwner is not null ? WindowStartupLocation.CenterOwner : WindowStartupLocation.CenterScreen,
			SizeToContent = SizeToContent.WidthAndHeight,
			ResizeMode = ResizeMode.NoResize,
			ShowInTaskbar = false,
			MinWidth = 360,
			MaxWidth = 520,
		};

		MessageBoxResult selectedResult = button switch {
			MessageBoxButton.OK => MessageBoxResult.OK,
			MessageBoxButton.YesNo => MessageBoxResult.No,
			_ => MessageBoxResult.Cancel,
		};

		Grid root = new();
		root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
		root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

		Grid contentGrid = new() { Margin = new Thickness(18, 18, 20, 16) };
		contentGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
		contentGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

		(IconNameEnum iconKind, string brushKey) = icon switch {
			MessageBoxImage.Error => (IconNameEnum.ErrorCircle_Regular, "Brush.Danger"),
			MessageBoxImage.Warning => (IconNameEnum.Warning_Regular, "Brush.Warning.Text"),
			MessageBoxImage.Question => (IconNameEnum.QuestionCircle_Regular, "Brush.Accent.Text"),
			_ => (IconNameEnum.Info_Regular, "Brush.Accent.Text"),
		};

		IconView iconView = new() {
			Icon = iconKind,
			FontSize = 24,
			Margin = new Thickness(0, 0, 14, 0),
			VerticalAlignment = VerticalAlignment.Top,
		};
		iconView.SetResourceReference(Control.ForegroundProperty, brushKey);
		Grid.SetColumn(iconView, 0);
		contentGrid.Children.Add(iconView);

		TextBlock messageBlock = new() {
			Text = messageBoxText,
			FontSize = 14,
			TextWrapping = TextWrapping.Wrap,
			VerticalAlignment = VerticalAlignment.Center,
			MaxWidth = 430,
		};
		messageBlock.SetResourceReference(TextBlock.ForegroundProperty, "Brush.Text.Primary");
		Grid.SetColumn(messageBlock, 1);
		contentGrid.Children.Add(messageBlock);

		Grid.SetRow(contentGrid, 0);
		root.Children.Add(contentGrid);

		Border footerBorder = new() {
			BorderThickness = new Thickness(0, 1, 0, 0),
			Padding = new Thickness(14, 10, 14, 10),
		};
		footerBorder.SetResourceReference(Border.BackgroundProperty, "Brush.Surface.StatusBar");
		footerBorder.SetResourceReference(Border.BorderBrushProperty, "Brush.Border.Subtle");

		StackPanel buttonPanel = new() {
			Orientation = Orientation.Horizontal,
			HorizontalAlignment = HorizontalAlignment.Right,
		};

		void AddActionButton(string text, MessageBoxResult result, bool isDefault, bool isCancel) {
			Button btn = new() {
				Content = text,
				MinWidth = 84,
				Height = 30,
				Padding = new Thickness(14, 0, 14, 0),
				Margin = new Thickness(8, 0, 0, 0),
				IsDefault = isDefault,
				IsCancel = isCancel,
			};
			if (isDefault && Application.Current?.TryFindResource("Button.Primary") is Style primaryStyle) {
				btn.Style = primaryStyle;
			}
			btn.Click += (_, _) => {
				selectedResult = result;
				dialog.DialogResult = result is MessageBoxResult.OK or MessageBoxResult.Yes;
			};
			buttonPanel.Children.Add(btn);
			if (isDefault) {
				dialog.ContentRendered += (_, _) => btn.Focus();
			}
		}

		switch (button) {
			case MessageBoxButton.OK:
				AddActionButton(L.Get("Common_Ok"), MessageBoxResult.OK, isDefault: true, isCancel: true);
				break;
			case MessageBoxButton.OKCancel:
				AddActionButton(L.Get("Common_Ok"), MessageBoxResult.OK, isDefault: defaultResult != MessageBoxResult.Cancel, isCancel: false);
				AddActionButton(L.Get("Common_Cancel"), MessageBoxResult.Cancel, isDefault: defaultResult == MessageBoxResult.Cancel, isCancel: true);
				break;
			case MessageBoxButton.YesNo:
				AddActionButton(L.Get("Common_Yes"), MessageBoxResult.Yes, isDefault: defaultResult == MessageBoxResult.Yes, isCancel: false);
				AddActionButton(L.Get("Common_No"), MessageBoxResult.No, isDefault: defaultResult != MessageBoxResult.Yes, isCancel: true);
				break;
			case MessageBoxButton.YesNoCancel:
				AddActionButton(L.Get("Common_Yes"), MessageBoxResult.Yes, isDefault: defaultResult == MessageBoxResult.Yes, isCancel: false);
				AddActionButton(L.Get("Common_No"), MessageBoxResult.No, isDefault: defaultResult == MessageBoxResult.No, isCancel: false);
				AddActionButton(L.Get("Common_Cancel"), MessageBoxResult.Cancel, isDefault: defaultResult is not (MessageBoxResult.Yes or MessageBoxResult.No), isCancel: true);
				break;
			default:
				AddActionButton(L.Get("Common_Ok"), MessageBoxResult.OK, isDefault: true, isCancel: true);
				break;
		}

		footerBorder.Child = buttonPanel;
		Grid.SetRow(footerBorder, 1);
		root.Children.Add(footerBorder);

		dialog.Content = root;
		_ = dialog.ShowDialog();
		return selectedResult;
	}
}
