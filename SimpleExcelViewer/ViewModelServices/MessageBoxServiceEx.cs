using DevExpress.Mvvm;
using DevExpress.Mvvm.UI;
using RW.Icons;
using SimpleExcelViewer.Controls;
using SimpleExcelViewer.Localization;
using System.Windows;
using System.Windows.Controls;

namespace SimpleExcelViewer.ViewModelServices;

public interface IMessageBoxServiceEx : IMessageBoxService {
	void ShowInformation(string content);
	void ShowWarning(string content);
	void ShowError(string content);
	void ShowError(string content, Exception exception);
	bool ShowYesNoQuestion(string content);
	bool ShowOkCancelQuestion(string content);
}

public class MessageBoxServiceEx : ServiceBase, IMessageBoxServiceEx {
	public string MessageTitle { get; set; } = AppConfig.DisplayAppName;

	public void ShowInformation(string content) {
		_ = Show(content, MessageTitle, MessageButton.OK, MessageIcon.Information, MessageResult.OK);
	}

	public void ShowWarning(string content) {
		_ = Show(content, MessageTitle, MessageButton.OK, MessageIcon.Warning, MessageResult.OK);
	}

	public void ShowError(string content) {
		_ = Show(content, MessageTitle, MessageButton.OK, MessageIcon.Error, MessageResult.OK);
	}

	public void ShowError(string content, Exception? exception) {
		string fullText = exception is null ? content : $"{content}\n{exception.Message}";
		_ = Show(fullText, MessageTitle, MessageButton.OK, MessageIcon.Error, MessageResult.OK);
	}

	public bool ShowYesNoQuestion(string content) {
		return Show(content, MessageTitle, MessageButton.YesNo, MessageIcon.Question, MessageResult.No) == MessageResult.Yes;
	}

	public bool ShowOkCancelQuestion(string content) {
		return Show(content, MessageTitle, MessageButton.OKCancel, MessageIcon.Question, MessageResult.OK) == MessageResult.OK;
	}

	public MessageResult Show(string messageBoxText, string caption, MessageButton button, MessageIcon icon, MessageResult defaultResult) {
		string resolvedTitle = string.IsNullOrWhiteSpace(caption) ? AppConfig.DisplayAppName : caption;
		if (Application.Current is null || !Application.Current.Dispatcher.CheckAccess()) {
			MessageBoxButton nativeBtn = button switch {
				MessageButton.OKCancel => MessageBoxButton.OKCancel,
				MessageButton.YesNo => MessageBoxButton.YesNo,
				MessageButton.YesNoCancel => MessageBoxButton.YesNoCancel,
				_ => MessageBoxButton.OK,
			};
			MessageBoxResult nativeRes = MessageBox.Show(messageBoxText, resolvedTitle, nativeBtn);
			return nativeRes switch {
				MessageBoxResult.OK => MessageResult.OK,
				MessageBoxResult.Yes => MessageResult.Yes,
				MessageBoxResult.No => MessageResult.No,
				_ => MessageResult.Cancel,
			};
		}

		Window? owner = AssociatedObject is not null ? Window.GetWindow(AssociatedObject) : Application.Current.MainWindow;
		if (owner is not null && !owner.IsLoaded) {
			owner = null;
		}

		WindowBase dialog = new() {
			Title = resolvedTitle,
			Owner = owner,
			WindowStartupLocation = owner is not null ? WindowStartupLocation.CenterOwner : WindowStartupLocation.CenterScreen,
			SizeToContent = SizeToContent.WidthAndHeight,
			ResizeMode = ResizeMode.NoResize,
			ShowInTaskbar = false,
			MinWidth = 360,
			MaxWidth = 520,
		};

		MessageResult selectedResult = button switch {
			MessageButton.OK => MessageResult.OK,
			MessageButton.YesNo => MessageResult.No,
			_ => MessageResult.Cancel,
		};

		Grid root = new();
		root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
		root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

		Grid contentGrid = new() { Margin = new Thickness(18, 18, 20, 16) };
		contentGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
		contentGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

		(IconNameEnum iconKind, string brushKey) = icon switch {
			MessageIcon.Error or MessageIcon.Hand or MessageIcon.Stop => (IconNameEnum.ErrorCircle_Regular, "Brush.Danger"),
			MessageIcon.Warning or MessageIcon.Exclamation => (IconNameEnum.Warning_Regular, "Brush.Warning.Text"),
			MessageIcon.Question => (IconNameEnum.QuestionCircle_Regular, "Brush.Accent.Text"),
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
			Padding = new Thickness(12, 8, 12, 10),
		};
		footerBorder.SetResourceReference(Border.BorderBrushProperty, "Brush.Border.Subtle");

		StackPanel buttonPanel = new() {
			Orientation = Orientation.Horizontal,
			HorizontalAlignment = HorizontalAlignment.Right,
		};

		void AddActionButton(string text, MessageResult result, bool isDefault, bool isCancel) {
			Button btn = new() {
				Content = text,
				MinWidth = 84,
				Height = 30,
				Margin = new Thickness(6, 0, 0, 0),
				IsDefault = isDefault,
				IsCancel = isCancel,
			};
			btn.Click += (_, _) => {
				selectedResult = result;
				dialog.DialogResult = result is MessageResult.OK or MessageResult.Yes;
			};
			buttonPanel.Children.Add(btn);
			if (isDefault) {
				dialog.ContentRendered += (_, _) => btn.Focus();
			}
		}

		switch (button) {
			case MessageButton.OK:
				AddActionButton(L.Get("Common_Ok"), MessageResult.OK, isDefault: true, isCancel: true);
				break;
			case MessageButton.OKCancel:
				AddActionButton(L.Get("Common_Ok"), MessageResult.OK, isDefault: defaultResult != MessageResult.Cancel, isCancel: false);
				AddActionButton(L.Get("Common_Cancel"), MessageResult.Cancel, isDefault: defaultResult == MessageResult.Cancel, isCancel: true);
				break;
			case MessageButton.YesNo:
				AddActionButton(L.Get("Common_Yes"), MessageResult.Yes, isDefault: defaultResult == MessageResult.Yes, isCancel: false);
				AddActionButton(L.Get("Common_No"), MessageResult.No, isDefault: defaultResult != MessageResult.Yes, isCancel: true);
				break;
			case MessageButton.YesNoCancel:
				AddActionButton(L.Get("Common_Yes"), MessageResult.Yes, isDefault: defaultResult == MessageResult.Yes, isCancel: false);
				AddActionButton(L.Get("Common_No"), MessageResult.No, isDefault: defaultResult == MessageResult.No, isCancel: false);
				AddActionButton(L.Get("Common_Cancel"), MessageResult.Cancel, isDefault: defaultResult is not (MessageResult.Yes or MessageResult.No), isCancel: true);
				break;
			default:
				AddActionButton(L.Get("Common_Ok"), MessageResult.OK, isDefault: true, isCancel: true);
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
