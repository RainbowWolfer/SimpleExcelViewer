using SimpleExcelViewer.Controls;
using SimpleExcelViewer.ViewModels;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Media3D;

namespace SimpleExcelViewer.ViewModelServices;

public record class DialogResult(bool? DialogResultFlag, DialogCommand? ResultDialogCommand);

internal static class DialogService {
	public static bool ShowOKCancel<TView>(object? parentViewModel, object? parameter = null, Window? owner = null)
		where TView : FrameworkElement, new() {
		DialogResult result = ShowDialog<TView>(parentViewModel, parameter, owner);
		return result.DialogResultFlag is true;
	}

	public static DialogResult ShowDialog<TView>(object? parentViewModel, object? parameter = null, Window? owner = null)
		where TView : FrameworkElement, new() {
		TView view = new();
		if (view.DataContext is not IDialogViewModel dialogViewModel) {
			throw new InvalidOperationException($"{typeof(TView).Name}.DataContext must implement IDialogViewModel.");
		}

		WindowBase window = new();
		dialogViewModel.InitializeDialogCommands();

		DialogWindowWrapper wrapper = new() {
			Window = window,
			Content = view,
			DialogViewModel = dialogViewModel,
		};
		window.Content = wrapper;

		if (parameter is IDialogOwnerSetter ownerSetter && ownerSetter.Owner is not null) {
			window.Owner = ownerSetter.Owner;
		} else {
			Window? resolvedOwner = owner ?? ResolveActiveOwnerWindow();
			if (resolvedOwner is not null && !ReferenceEquals(resolvedOwner, window)) {
				window.Owner = resolvedOwner;
			}
		}

		window.SetBinding(Window.TitleProperty, new Binding(nameof(dialogViewModel.DialogTitle)) { Source = dialogViewModel });
		if (dialogViewModel.DialogIcon is not null) {
			window.SetBinding(Window.IconProperty, new Binding(nameof(dialogViewModel.DialogIcon)) { Source = dialogViewModel });
		}

		DialogWindowParameter p = dialogViewModel.DialogWindowParameter;
		window.ResizeMode = p.ResizeMode;
		window.SizeToContent = p.SizeToContent;
		window.WindowStartupLocation = window.Owner is not null ? p.WindowStartupLocation : WindowStartupLocation.CenterScreen;
		window.ShowInTaskbar = p.ShowInTaskbar;
		window.AllowsTransparency = p.AllowsTransparency;
		window.AllowDrop = p.AllowDrop;
		window.Topmost = p.TopMost;

		bool windowClosedNotified = false;
		void NotifyClosedOnce() {
			if (!windowClosedNotified) {
				windowClosedNotified = true;
				dialogViewModel.OnWindowClosed();
			}
		}
		window.Closed += (_, _) => NotifyClosedOnce();

		if (p.EscapeToClose) {
			window.PreviewKeyDown += (_, e) => {
				if (e.Key == Key.Escape && TryDismissOpenPopupInSubtree(window)) {
					e.Handled = true;
				}
			};
			window.KeyDown += (_, e) => {
				if (e.Key == Key.Escape && !e.Handled) {
					e.Handled = true;
					window.Close();
				}
			};
		}

		view.Loaded += (_, _) => dialogViewModel.LoadedCommand.Execute(null);

		window.ContentRendered += (_, _) => {
			if (!window.IsKeyboardFocusWithin) {
				window.Focus();
				_ = window.MoveFocus(new TraversalRequest(FocusNavigationDirection.First));
			}
		};

		dialogViewModel.InitializeContext(parentViewModel ?? new object(), parameter);
		dialogViewModel.OnWindowInitialized(window);

		bool? resultFlag = window.ShowDialog();
		return new DialogResult(resultFlag, wrapper.ResultDialogCommand);
	}

	internal static Window? ResolveActiveOwnerWindow() {
		Application? app = Application.Current;
		if (app is null) {
			return null;
		}
		foreach (Window candidate in app.Windows) {
			if (candidate.IsLoaded && candidate.IsActive) {
				return candidate;
			}
		}
		return app.MainWindow is { IsLoaded: true } main ? main : null;
	}

	private static bool TryDismissOpenPopupInSubtree(DependencyObject? node) {
		if (node is null) {
			return false;
		}
		if (node is ComboBox { IsDropDownOpen: true } comboBox) {
			comboBox.IsDropDownOpen = false;
			return true;
		}
		if (node is Popup { IsOpen: true } popup) {
			popup.IsOpen = false;
			return true;
		}
		if (node is Visual or Visual3D) {
			int count = VisualTreeHelper.GetChildrenCount(node);
			for (int i = 0; i < count; i++) {
				if (TryDismissOpenPopupInSubtree(VisualTreeHelper.GetChild(node, i))) {
					return true;
				}
			}
		}
		return false;
	}
}
