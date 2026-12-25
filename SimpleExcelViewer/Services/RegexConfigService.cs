using RW.Common;
using RW.Common.Models;
using RW.Common.WPF.Helpers;
using SimpleExcelViewer.Configs;
using SimpleExcelViewer.Utilities;
using SimpleExcelViewer.ViewModels;
using System.IO;
using System.Text.Json;

namespace SimpleExcelViewer.Services;

public interface IRegexConfigService {
	event TypedEventHandler<IRegexConfigService, EventArgs>? RegexConfigChanged;
	RegexConfigModel? RegexConfigModel { get; }
	IEnumerable<RegexConfigItem> GetRegexConfigItems();
	void SaveRegexConfigItems(IEnumerable<RegexConfigItem> items);
}

internal sealed class RegexConfigService : IRegexConfigService {
	public static RegexConfigService Instance { get; } = new();

	public event TypedEventHandler<IRegexConfigService, EventArgs>? RegexConfigChanged;

	private readonly object syncLock = new();
	private bool loaded;
	private RegexConfigModel? model;

	public RegexConfigModel? RegexConfigModel {
		get {
			EnsureLoaded();
			return model;
		}
	}

	private RegexConfigService() {
	}

	private void EnsureLoaded() {
		if (loaded) {
			return;
		}
		lock (syncLock) {
			if (loaded) {
				return;
			}
			ReloadCore();
			loaded = true;
		}
	}

	private void ReloadCore() {
		try {
			string filePath = AppFolderConfig.Instance.RegexConfigFilePath;
			if (!File.Exists(filePath)) {
				model = null;
				return;
			}
			using FileStream stream = new(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
			model = JsonSerializer.Deserialize(stream, AppJsonContext.Default.RegexConfigModel);
		} catch (Exception ex) {
			DebugLog.LogHandledException(ex, nameof(RegexConfigService));
		}
	}

	public IEnumerable<RegexConfigItem> GetRegexConfigItems() {
		RegexConfigModel? current = RegexConfigModel;
		if (current?.Items is null) {
			yield break;
		}

		foreach (RegexConfigModelItem item in current.Items) {
			RegexConfigItem r = new() {
				Regex = item.Regex,
			};

			r.BackColor.Color = item.BackColor.ToMediaColor();
			r.TextColor.Color = item.TextColor.ToMediaColor();

			r.EnableTextColor = item.EnableTextColor;
			r.EnableBackColor = item.EnableBackColor;

			yield return r;
		}
	}

	public void SaveRegexConfigItems(IEnumerable<RegexConfigItem> items) {
		try {
			AppFolderConfig.Instance.EnsureDataFolder();
			string filePath = AppFolderConfig.Instance.RegexConfigFilePath;

			RegexConfigModel nextModel = new() {
				Items = [.. items.Select(x => new RegexConfigModelItem {
					Regex = x.Regex,
					BackColor = x.BackColor.Color.ToSimpleColor(),
					TextColor = x.TextColor.Color.ToSimpleColor(),
					EnableBackColor = x.EnableBackColor,
					EnableTextColor = x.EnableTextColor,
				})],
			};

			lock (syncLock) {
				model = nextModel;
				loaded = true;
			}

			RegexConfigChanged?.Invoke(this, EventArgs.Empty);

			string tempPath = filePath + ".tmp";
			byte[] utf8Json = JsonSerializer.SerializeToUtf8Bytes(nextModel, AppJsonContext.Default.RegexConfigModel);
			File.WriteAllBytes(tempPath, utf8Json);
			File.Move(tempPath, filePath, overwrite: true);
		} catch (Exception ex) {
			DebugLog.LogHandledException(ex, nameof(RegexConfigService));
		}
	}
}

public sealed class RegexConfigModel {
	public RegexConfigModelItem[] Items { get; init; } = [];
}

public sealed class RegexConfigModelItem {
	public string Regex { get; init; } = string.Empty;
	public bool EnableBackColor { get; init; }
	public bool EnableTextColor { get; init; }
	public SimpleColor BackColor { get; init; }
	public SimpleColor TextColor { get; init; }
}
