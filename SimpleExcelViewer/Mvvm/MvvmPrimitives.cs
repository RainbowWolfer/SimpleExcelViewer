using System.Collections.Concurrent;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows.Input;

namespace SimpleExcelViewer.Mvvm;

/// <summary>
/// 零第三方依赖、零 Expression 表达式树分配的轻量通知基类（缓存 PropertyChangedEventArgs 实例）。
/// </summary>
public abstract class BindableBase : INotifyPropertyChanged {
	private static readonly ConcurrentDictionary<string, PropertyChangedEventArgs> EventArgsCache = new(StringComparer.Ordinal);

	private Dictionary<string, object?>? propertyBag;

	public event PropertyChangedEventHandler? PropertyChanged;

	protected T GetValue<T>([CallerMemberName] string propertyName = "") {
		if (propertyBag is not null && propertyBag.TryGetValue(propertyName, out object? value) && value is not null) {
			return (T)value;
		}
		return default!;
	}

	protected bool SetValue<T>(T value, [CallerMemberName] string propertyName = "") {
		propertyBag ??= new Dictionary<string, object?>(StringComparer.Ordinal);
		if (propertyBag.TryGetValue(propertyName, out object? existing)) {
			T? oldTyped = existing is null ? default : (T)existing;
			if (EqualityComparer<T>.Default.Equals(oldTyped!, value)) {
				return false;
			}
		} else if (EqualityComparer<T>.Default.Equals(default!, value)) {
			propertyBag[propertyName] = value;
			return false;
		}

		propertyBag[propertyName] = value;
		RaisePropertyChanged(propertyName);
		return true;
	}

	protected bool SetField<T>(ref T storage, T value, [CallerMemberName] string propertyName = "") {
		if (EqualityComparer<T>.Default.Equals(storage, value)) {
			return false;
		}
		storage = value;
		RaisePropertyChanged(propertyName);
		return true;
	}

	protected void RaisePropertyChanged([CallerMemberName] string propertyName = "") {
		PropertyChangedEventHandler? handler = PropertyChanged;
		if (handler is not null) {
			PropertyChangedEventArgs args = EventArgsCache.GetOrAdd(propertyName, static name => new PropertyChangedEventArgs(name));
			handler(this, args);
		}
	}

	protected void RaisePropertiesChanged(params ReadOnlySpan<string> propertyNames) {
		PropertyChangedEventHandler? handler = PropertyChanged;
		if (handler is null) {
			return;
		}
		if (propertyNames.IsEmpty) {
			handler(this, EventArgsCache.GetOrAdd(string.Empty, static name => new PropertyChangedEventArgs(name)));
			return;
		}
		foreach (string name in propertyNames) {
			handler(this, EventArgsCache.GetOrAdd(name, static n => new PropertyChangedEventArgs(n)));
		}
	}
}

public interface IDelegateCommand : ICommand {
	void RaiseCanExecuteChanged();
}

public sealed class DelegateCommand(Action execute, Func<bool>? canExecute = null) : IDelegateCommand {
	private readonly Action execute = execute ?? throw new ArgumentNullException(nameof(execute));
	private EventHandler? internalCanExecuteChanged;

	public event EventHandler? CanExecuteChanged {
		add {
			if (canExecute is not null) {
				CommandManager.RequerySuggested += value;
			}
			internalCanExecuteChanged += value;
		}
		remove {
			if (canExecute is not null) {
				CommandManager.RequerySuggested -= value;
			}
			internalCanExecuteChanged -= value;
		}
	}

	public bool CanExecute(object? parameter) => canExecute?.Invoke() ?? true;

	public void Execute(object? parameter) {
		if (CanExecute(parameter)) {
			execute();
		}
	}

	public void RaiseCanExecuteChanged() {
		internalCanExecuteChanged?.Invoke(this, EventArgs.Empty);
		CommandManager.InvalidateRequerySuggested();
	}
}

public sealed class DelegateCommand<T>(Action<T> execute, Func<T, bool>? canExecute = null) : IDelegateCommand {
	private static readonly bool AllowsNull = !typeof(T).IsValueType || Nullable.GetUnderlyingType(typeof(T)) is not null;

	private readonly Action<T> execute = execute ?? throw new ArgumentNullException(nameof(execute));
	private EventHandler? internalCanExecuteChanged;

	public event EventHandler? CanExecuteChanged {
		add {
			if (canExecute is not null) {
				CommandManager.RequerySuggested += value;
			}
			internalCanExecuteChanged += value;
		}
		remove {
			if (canExecute is not null) {
				CommandManager.RequerySuggested -= value;
			}
			internalCanExecuteChanged -= value;
		}
	}

	public bool CanExecute(object? parameter) {
		if (!TryConvertParameter(parameter, out T typed)) {
			return false;
		}
		return canExecute?.Invoke(typed) ?? true;
	}

	public void Execute(object? parameter) {
		if (TryConvertParameter(parameter, out T typed) && (canExecute?.Invoke(typed) ?? true)) {
			execute(typed);
		}
	}

	public void RaiseCanExecuteChanged() {
		internalCanExecuteChanged?.Invoke(this, EventArgs.Empty);
		CommandManager.InvalidateRequerySuggested();
	}

	private static bool TryConvertParameter(object? parameter, out T typed) {
		if (parameter is T matched) {
			typed = matched;
			return true;
		}
		if (parameter is null && AllowsNull) {
			typed = default!;
			return true;
		}
		typed = default!;
		return false;
	}
}

public sealed class AsyncCommand(Func<Task> executeAsync, Func<bool>? canExecute = null) : IDelegateCommand {
	private readonly Func<Task> executeAsync = executeAsync ?? throw new ArgumentNullException(nameof(executeAsync));
	private EventHandler? internalCanExecuteChanged;
	private bool isExecuting;

	public event EventHandler? CanExecuteChanged {
		add {
			CommandManager.RequerySuggested += value;
			internalCanExecuteChanged += value;
		}
		remove {
			CommandManager.RequerySuggested -= value;
			internalCanExecuteChanged -= value;
		}
	}

	public bool CanExecute(object? parameter) => !isExecuting && (canExecute?.Invoke() ?? true);

	public async void Execute(object? parameter) {
		if (!CanExecute(parameter)) {
			return;
		}
		isExecuting = true;
		RaiseCanExecuteChanged();
		try {
			await executeAsync();
		} finally {
			isExecuting = false;
			RaiseCanExecuteChanged();
		}
	}

	public void RaiseCanExecuteChanged() {
		internalCanExecuteChanged?.Invoke(this, EventArgs.Empty);
		CommandManager.InvalidateRequerySuggested();
	}
}

public sealed class AsyncCommand<T>(Func<T, Task> executeAsync, Func<T, bool>? canExecute = null) : IDelegateCommand {
	private static readonly bool AllowsNull = !typeof(T).IsValueType || Nullable.GetUnderlyingType(typeof(T)) is not null;

	private readonly Func<T, Task> executeAsync = executeAsync ?? throw new ArgumentNullException(nameof(executeAsync));
	private EventHandler? internalCanExecuteChanged;
	private bool isExecuting;

	public event EventHandler? CanExecuteChanged {
		add {
			CommandManager.RequerySuggested += value;
			internalCanExecuteChanged += value;
		}
		remove {
			CommandManager.RequerySuggested -= value;
			internalCanExecuteChanged -= value;
		}
	}

	public bool CanExecute(object? parameter) {
		if (isExecuting || !TryConvertParameter(parameter, out T typed)) {
			return false;
		}
		return canExecute?.Invoke(typed) ?? true;
	}

	public async void Execute(object? parameter) {
		if (isExecuting || !TryConvertParameter(parameter, out T typed) || !(canExecute?.Invoke(typed) ?? true)) {
			return;
		}
		isExecuting = true;
		RaiseCanExecuteChanged();
		try {
			await executeAsync(typed);
		} finally {
			isExecuting = false;
			RaiseCanExecuteChanged();
		}
	}

	public void RaiseCanExecuteChanged() {
		internalCanExecuteChanged?.Invoke(this, EventArgs.Empty);
		CommandManager.InvalidateRequerySuggested();
	}

	private static bool TryConvertParameter(object? parameter, out T typed) {
		if (parameter is T matched) {
			typed = matched;
			return true;
		}
		if (parameter is null && AllowsNull) {
			typed = default!;
			return true;
		}
		typed = default!;
		return false;
	}
}
