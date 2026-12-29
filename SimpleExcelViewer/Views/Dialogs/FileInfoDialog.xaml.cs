using RW.Common.WPF.Helpers;
using SimpleExcelViewer.Converters;
using SimpleExcelViewer.Localization;
using SimpleExcelViewer.Mvvm;
using SimpleExcelViewer.ViewModels;
using System.Globalization;
using System.IO;
using System.Windows.Controls;

namespace SimpleExcelViewer.Views.Dialogs;

public partial class FileInfoDialog : UserControl {
	public FileInfoDialog() {
		InitializeComponent();
		DataContext = new FileInfoDialogViewModel();
	}
}

public record class FileInfoDialogParameter(FileInfo FileInfo);

internal class FileInfoDialogViewModel : DialogViewModelOk<FileInfoDialogParameter> {
	public FileInfo FileInfo {
		get => GetValue<FileInfo>();
		set => SetValue(value);
	}

	public string HeaderSubtitle {
		get => GetValue<string>() ?? string.Empty;
		private set => SetValue(value);
	}

	public string FileSizeDetailText {
		get => GetValue<string>() ?? string.Empty;
		private set => SetValue(value);
	}

	public string CreatedTimeText {
		get => GetValue<string>() ?? string.Empty;
		private set => SetValue(value);
	}

	public string ModifiedTimeText {
		get => GetValue<string>() ?? string.Empty;
		private set => SetValue(value);
	}

	public string AccessedTimeText {
		get => GetValue<string>() ?? string.Empty;
		private set => SetValue(value);
	}

	public string ReadOnlyText {
		get => GetValue<string>() ?? string.Empty;
		private set => SetValue(value);
	}

	private DelegateCommand? copyPathCommand;
	public IDelegateCommand CopyPathCommand => copyPathCommand ??= new(() => FileInfo?.FullName.CopyToClipboard());

	private DelegateCommand? revealInExplorerCommand;
	public IDelegateCommand RevealInExplorerCommand => revealInExplorerCommand ??= new(() => {
		if (FileInfo is not null) {
			MainView.RevealFileInExplorer(FileInfo.FullName);
		}
	});

	protected override void OnInitialized() {
		base.OnInitialized();

		DialogTitle = L.Get("Dialog_FileInfo");
		FileInfo = Parameter.FileInfo;

		long length = FileInfo.Exists ? FileInfo.Length : 0;
		string readableSize = FileSizeConverter.Format(length);
		string ext = FileInfo.Extension.TrimStart('.').ToUpperInvariant();
		HeaderSubtitle = string.IsNullOrEmpty(ext) ? readableSize : $"{readableSize} · {ext}";
		FileSizeDetailText = L.Format("FileInfo_BytesFormat", readableSize, length);
		CreatedTimeText = FormatTimestamp(FileInfo.CreationTime);
		ModifiedTimeText = FormatTimestamp(FileInfo.LastWriteTime);
		AccessedTimeText = FormatTimestamp(FileInfo.LastAccessTime);
		ReadOnlyText = L.Get(FileInfo.IsReadOnly ? "Common_Yes" : "Common_No");
	}

	private static string FormatTimestamp(DateTime dt) {
		return dt.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
	}
}
