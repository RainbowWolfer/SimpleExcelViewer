using System.ComponentModel;

namespace SimpleExcelViewer.Enums;

/// <summary>
/// 界面语言。数值保持与旧版设置文件兼容（English = 0，Chinese = 1），其余旧值统一按 System 处理。
/// </summary>
public enum AppLanguage {
	[Description("English")] English = 0,
	[Description("简体中文")] ChineseSimplified = 1,
	[Description("System")] System = 100,
}
