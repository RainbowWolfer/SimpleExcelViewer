using RW.Base.WPF.Events;

namespace SimpleExcelViewer.Events;

internal class MainWindowPreviewKeyDownEvent : PubSubEvent<System.Windows.Input.KeyEventArgs>;

/// <summary>主窗口确认即将关闭时广播（保存会话与窗口位置）。</summary>
internal class AppClosingEvent : PubSubEvent<bool>;
