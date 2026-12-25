using Newtonsoft.Json;
using RW.Base.WPF.DependencyInjections;
using SimpleExcelViewer.Configs;
using SimpleExcelViewer.ViewModels;
using System.Diagnostics;
using System.IO;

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
internal sealed class SessionService(AppFolderConfig folderConfig) : ISessionService, ISingletonDependency {
	public SessionModel? Load() {
		try {
			string path = folderConfig.SessionFilePath;
			if (!File.Exists(path)) {
				return null;
			}
			return JsonConvert.DeserializeObject<SessionModel>(File.ReadAllText(path));
		} catch (Exception ex) {
			Debug.WriteLine(ex);
			return null;
		}
	}

	public void Save(SessionModel session) {
		try {
			string path = folderConfig.SessionFilePath;
			string temp = path + ".tmp";
			File.WriteAllText(temp, JsonConvert.SerializeObject(session, Formatting.Indented));
			File.Move(temp, path, overwrite: true);
		} catch (Exception ex) {
			Debug.WriteLine(ex);
		}
	}
}
