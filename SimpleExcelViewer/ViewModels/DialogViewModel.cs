using SimpleExcelViewer.Mvvm;
using SimpleExcelViewer.ViewModelServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace SimpleExcelViewer.ViewModels;

public interface IDialogViewModel {
	string DialogTitle { get; }
	ImageSource? DialogIcon { get; }
	DialogWindowParameter DialogWindowParameter { get; }
	IReadOnlyList<DialogCommand> DialogCommands { get; }
	IDelegateCommand LoadedCommand { get; }

	void InitializeDialogCommands();
	void InitializeContext(object parentViewModel, object? parameter);
	void OnWindowInitialized(Window window);
	DialogCommandResult? HandleDialogCommand(DialogCommand command);
	void OnWindowClosed();
}

public class DialogCommand : BindableBase {
	public object? Tag {
		get => GetValue<object?>();
		set => SetValue(value);
	}

	public string Content {
		get => GetValue<string>() ?? string.Empty;
		set => SetValue(value);
	}

	public object? Icon {
		get => GetValue<object?>();
		set => SetValue(value);
	}

	public ICommand? Command {
		get => GetValue<ICommand?>();
		set => SetValue(value);
	}

	public bool IsEnabled {
		get => GetValue<bool>();
		set => SetValue(value);
	}

	public bool IsDefault {
		get => GetValue<bool>();
		set => SetValue(value);
	}

	public bool IsCancel {
		get => GetValue<bool>();
		set => SetValue(value);
	}

	public DialogCommand() {
		Tag = null;
		Content = string.Empty;
		Icon = null;
		Command = null;
		IsEnabled = true;
	}

	public DialogCommand(object tag, string content, ICommand command) {
		Tag = tag;
		Content = content;
		Icon = null;
		Command = command;
		IsEnabled = true;
	}

	public DialogCommand(object tag, string content, object? icon, ICommand command, bool isEnabled) {
		Tag = tag;
		Content = content;
		Icon = icon;
		Command = command;
		IsEnabled = isEnabled;
	}
}

public class DialogCommandResult {
	public bool CloseWindow { get; set; } = true;
	public bool? DialogResultFlag { get; set; } = null;
}

public interface IDialogOwnerSetter {
	Window? Owner { get; }
}

public record class DialogWindowParameter(
	WindowStartupLocation WindowStartupLocation = WindowStartupLocation.CenterOwner,
	ResizeMode ResizeMode = ResizeMode.NoResize,
	SizeToContent SizeToContent = SizeToContent.WidthAndHeight,
	WindowStyle WindowStyle = WindowStyle.SingleBorderWindow,
	bool ShowInTaskbar = false,
	bool AllowsTransparency = false,
	bool AllowDrop = true,
	bool TopMost = false,
	bool EscapeToClose = true
) {
	public static DialogWindowParameter Default { get; } = new();

	public static DialogWindowParameter Resizable { get; } = Default with {
		ResizeMode = ResizeMode.CanResize,
		SizeToContent = SizeToContent.Manual,
	};
}

public abstract class DialogViewModel<T> : BindableBase, IDialogViewModel {
	public string DialogTitle {
		get => GetValue<string>() ?? string.Empty;
		set => SetValue(value);
	}

	public ImageSource? DialogIcon {
		get => GetValue<ImageSource?>();
		set => SetValue(value);
	}

	public virtual DialogWindowParameter DialogWindowParameter { get; } = DialogWindowParameter.Default;

	public IReadOnlyList<DialogCommand> DialogCommands {
		get => GetValue<IReadOnlyList<DialogCommand>>() ?? [];
		set => SetValue(value);
	}

	public T Parameter {
		get => GetValue<T>();
		protected set => SetValue(value);
	}

	public object ParentViewModel {
		get => GetValue<object>();
		set => SetValue(value);
	}

	protected DialogViewModel() {
		DialogTitle = string.Empty;
	}

	public void InitializeDialogCommands() {
		DialogCommands = [.. GetDialogCommands()];
	}

	public void InitializeContext(object parentViewModel, object? parameter) {
		ParentViewModel = parentViewModel;
		if (parameter is T typedParameter) {
			Parameter = typedParameter;
		}
		OnInitialized();
	}

	protected virtual void OnInitialized() {
	}

	protected virtual IEnumerable<DialogCommand> GetDialogCommands() {
		yield break;
	}

	public virtual void OnWindowInitialized(Window window) {
	}

	public virtual void OnWindowClosed() {
	}

	public virtual DialogCommandResult? HandleDialogCommand(DialogCommand command) {
		ICommand? cmd = command.Command;
		if (cmd is null) {
			return null;
		}

		DialogCommandResult result = new();
		if (command.IsEnabled && cmd.CanExecute(result)) {
			cmd.Execute(result);
		}
		return result;
	}

	private DelegateCommand? loadedCommand;
	public IDelegateCommand LoadedCommand => loadedCommand ??= new(Loaded);
	protected virtual void Loaded() {
	}
}

public abstract class DialogViewModelOk<T> : DialogViewModel<T> {
	protected DialogCommand ConfirmDialogCommand { get; }

	protected DialogViewModelOk() {
		ConfirmDialogCommand = new DialogCommand(MessageBoxResult.OK, Localization.L.Get("Common_Ok"), ConfirmCommand) {
			IsDefault = true,
			IsCancel = true,
		};
	}

	public void RefreshLocalizedCommands() {
		ConfirmDialogCommand.Content = Localization.L.Get("Common_Ok");
	}

	protected override IEnumerable<DialogCommand> GetDialogCommands() {
		yield return ConfirmDialogCommand;
	}

	private DelegateCommand<DialogCommandResult>? confirmCommand;
	public IDelegateCommand ConfirmCommand => confirmCommand ??= new(Confirm);
	protected virtual void Confirm(DialogCommandResult result) {
		result.CloseWindow = true;
		result.DialogResultFlag = true;
		OnConfirmed();
	}

	protected virtual void OnConfirmed() {
	}
}

public abstract class DialogViewModelOkCancel<T> : DialogViewModel<T> {
	protected DialogCommand ConfirmDialogCommand { get; }
	protected DialogCommand CancelDialogCommand { get; }

	protected DialogViewModelOkCancel() {
		ConfirmDialogCommand = new DialogCommand(MessageBoxResult.OK, Localization.L.Get("Common_Confirm"), ConfirmCommand) {
			IsDefault = true,
		};
		CancelDialogCommand = new DialogCommand(MessageBoxResult.Cancel, Localization.L.Get("Common_Cancel"), CancelCommand) {
			IsCancel = true,
		};
	}

	public void RefreshLocalizedCommands() {
		ConfirmDialogCommand.Content = Localization.L.Get("Common_Confirm");
		CancelDialogCommand.Content = Localization.L.Get("Common_Cancel");
	}

	protected override IEnumerable<DialogCommand> GetDialogCommands() {
		yield return ConfirmDialogCommand;
		yield return CancelDialogCommand;
	}

	private DelegateCommand<DialogCommandResult>? confirmCommand;
	public IDelegateCommand ConfirmCommand => confirmCommand ??= new(Confirm);
	protected virtual void Confirm(DialogCommandResult result) {
		if (Validate(out string message)) {
			if (OnConfirmed()) {
				result.CloseWindow = true;
				result.DialogResultFlag = true;
			} else {
				result.CloseWindow = false;
				result.DialogResultFlag = null;
			}
		} else {
			result.CloseWindow = false;
			result.DialogResultFlag = null;
			ShowErrorDialog(message);
		}
	}

	private DelegateCommand<DialogCommandResult>? cancelCommand;
	public IDelegateCommand CancelCommand => cancelCommand ??= new(Cancel);
	protected virtual void Cancel(DialogCommandResult result) {
		result.CloseWindow = true;
		result.DialogResultFlag = false;
	}

	protected virtual bool Validate(out string message) {
		message = string.Empty;
		return true;
	}

	protected virtual void ShowErrorDialog(string message) {
		AppMessageBox.ShowError(message);
	}

	protected virtual bool OnConfirmed() {
		return true;
	}
}
