using SimpleExcelViewer.ViewModels;
using System.Text.Json.Serialization;

namespace SimpleExcelViewer.Services;

[JsonSourceGenerationOptions(
	WriteIndented = true,
	PropertyNameCaseInsensitive = true,
	AllowTrailingCommas = true,
	ReadCommentHandling = System.Text.Json.JsonCommentHandling.Skip,
	NumberHandling = JsonNumberHandling.AllowReadingFromString | JsonNumberHandling.AllowNamedFloatingPointLiterals
)]
[JsonSerializable(typeof(AppSettingsModel))]
[JsonSerializable(typeof(SessionModel))]
[JsonSerializable(typeof(TabSessionState))]
[JsonSerializable(typeof(List<RecentFileItemModel>))]
[JsonSerializable(typeof(RegexConfigModel))]
internal partial class AppJsonContext : JsonSerializerContext;
