using SimpleExcelViewer.Enums;
using System.ComponentModel;
using System.Globalization;
using System.Windows.Data;
using System.Windows.Markup;

namespace SimpleExcelViewer.Localization;

/// <summary>
/// 可热切换的界面语言管理器。XAML 通过 {l:Loc Key} 绑定到索引器，切换语言时广播 "Item[]" 变更，
/// 所有已绑定文本即时刷新，无需重启或重建窗口；代码侧文案通过 <see cref="L"/> 在使用时按当前语言取值。
/// </summary>
public sealed class LocalizationManager : INotifyPropertyChanged {
	public static LocalizationManager Instance { get; } = new();

	private IReadOnlyDictionary<string, string> _current = Strings.English;

	public AppLanguage Language { get; private set; } = AppLanguage.English;

	/// <summary>实际生效的语言（System 已解析为具体语言）。</summary>
	public AppLanguage EffectiveLanguage { get; private set; } = AppLanguage.English;

	public CultureInfo Culture { get; private set; } = CultureInfo.GetCultureInfo("en-US");

	public event PropertyChangedEventHandler? PropertyChanged;

	/// <summary>语言切换完成后触发（代码侧缓存文案的对象据此刷新）。</summary>
	public event Action? LanguageChanged;

	private LocalizationManager() {
	}

	public string this[string key] {
		get {
			if (_current.TryGetValue(key, out string? value)) {
				return value;
			}
			return Strings.English.TryGetValue(key, out string? fallback) ? fallback : key;
		}
	}

	public static AppLanguage Resolve(AppLanguage language) {
		if (language is AppLanguage.English or AppLanguage.ChineseSimplified) {
			return language;
		}
		string ui = CultureInfo.InstalledUICulture.Name;
		return ui.StartsWith("zh", StringComparison.OrdinalIgnoreCase) ? AppLanguage.ChineseSimplified : AppLanguage.English;
	}

	public void SetLanguage(AppLanguage language) {
		AppLanguage effective = Resolve(language);
		bool changed = effective != EffectiveLanguage || language != Language;
		Language = language;
		EffectiveLanguage = effective;
		_current = effective == AppLanguage.ChineseSimplified ? Strings.ChineseSimplified : Strings.English;
		Culture = CultureInfo.GetCultureInfo(effective == AppLanguage.ChineseSimplified ? "zh-CN" : "en-US");
		CultureInfo.CurrentUICulture = Culture;
		CultureInfo.DefaultThreadCurrentUICulture = Culture;
		if (!changed) {
			return;
		}
		PropertyChanged?.Invoke(this, new PropertyChangedEventArgs("Item[]"));
		PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Language)));
		PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(EffectiveLanguage)));
		LanguageChanged?.Invoke();
	}
}

/// <summary>代码侧取当前语言文案的简写。</summary>
public static class L {
	public static string Get(string key) => LocalizationManager.Instance[key];

	public static string Format(string key, params object?[] args) {
		return string.Format(LocalizationManager.Instance.Culture, LocalizationManager.Instance[key], args);
	}
}

/// <summary>
/// XAML 标记扩展：{l:Loc Key}。生成指向 LocalizationManager 索引器的单向绑定，语言切换时自动刷新。
/// </summary>
[MarkupExtensionReturnType(typeof(object))]
public sealed class LocExtension : MarkupExtension {
	public LocExtension() {
	}

	public LocExtension(string key) {
		Key = key;
	}

	[ConstructorArgument("key")]
	public string Key { get; set; } = string.Empty;

	public string? StringFormat { get; set; }

	public override object ProvideValue(IServiceProvider serviceProvider) {
		Binding binding = new($"[{Key}]") {
			Source = LocalizationManager.Instance,
			Mode = BindingMode.OneWay,
			StringFormat = StringFormat,
		};
		return binding.ProvideValue(serviceProvider);
	}
}

/// <summary>
/// 枚举 / 任意键的本地化转换器：values[0] 为枚举值，values[1] 绑定 LocalizationManager.Language 作为刷新触发器。
/// 文案键规则：Enum_{类型名}_{值名}。
/// </summary>
public sealed class LocEnumConverter : IMultiValueConverter, IValueConverter {
	public static LocEnumConverter Instance { get; } = new();

	public static string Translate(object? value) {
		if (value is null) {
			return string.Empty;
		}
		if (value is Enum e) {
			return L.Get($"Enum_{e.GetType().Name}_{e}");
		}
		return value.ToString() ?? string.Empty;
	}

	public object Convert(object[] values, Type targetType, object parameter, CultureInfo culture) {
		return values.Length > 0 ? Translate(values[0]) : string.Empty;
	}

	public object[] ConvertBack(object value, Type[] targetTypes, object parameter, CultureInfo culture) {
		throw new NotSupportedException();
	}

	public object Convert(object value, Type targetType, object parameter, CultureInfo culture) => Translate(value);

	public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) {
		throw new NotSupportedException();
	}
}
