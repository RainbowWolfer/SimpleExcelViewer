using SimpleExcelViewer.Configs;
using SimpleExcelViewer.ViewModels;
using System.Diagnostics;
using System.IO;
using System.Text.Json;

namespace SimpleExcelViewer.Services;

public interface ISessionService {
	SessionModel? Load();
	void Save(SessionModel session);
}

public sealed class SessionModel {
	public List<TabSessionState> Tabs { get; set; } = [];
	public int SelectedIndex { get; set; }
}

/// <summary>
/// 会话持久化：关闭时记住打开的标签页及每个文件的视图状态（工作表、转置、列宽、滚动位置、尾随模式）。
/// </summary>
internal sealed class SessionService : ISessionService {
	public static SessionService Instance { get; } = new();

	private SessionService() {
	}

	public SessionModel? Load() {
		try {
			string path = AppFolderConfig.Instance.SessionFilePath;
			if (!File.Exists(path)) {
				return null;
			}
			using FileStream stream = new(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
			return JsonSerializer.Deserialize(stream, AppJsonContext.Default.SessionModel);
		} catch (Exception ex) {
			Debug.WriteLine(ex);
			return null;
		}
	}

	public void Save(SessionModel session) {
		try {
			AppFolderConfig.Instance.EnsureDataFolder();
			string path = AppFolderConfig.Instance.SessionFilePath;
			string temp = path + ".tmp";
			byte[] utf8Json = JsonSerializer.SerializeToUtf8Bytes(session, AppJsonContext.Default.SessionModel);
			File.WriteAllBytes(temp, utf8Json);
			File.Move(temp, path, overwrite: true);
		} catch (Exception ex) {
			Debug.WriteLine(ex);
		}
	}
}
