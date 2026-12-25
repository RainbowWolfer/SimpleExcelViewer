using DevExpress.Mvvm.UI;
using SimpleExcelViewer.ViewModels;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;

namespace SimpleExcelViewer.Views;

/// <summary>
/// 标签页内容宿主：在 View 层为每个 TabItemViewModel 缓存唯一的 TabView 实例，
/// 切换标签时不重建 FastWpfGrid（保留滚动、选区与位图缓冲），ViewModel 不再持有任何 View 引用。
/// 标签页 ViewModel 释放时自动释放对应网格的非托管位图缓冲。
/// </summary>
public sealed class TabContentHost : ContentControl {
	private static readonly ConditionalWeakTable<TabItemViewModel, TabView> ViewCache = [];

	public static readonly DependencyProperty ItemProperty = DependencyProperty.Register(
		nameof(Item),
		typeof(object),
		typeof(TabContentHost),
		new PropertyMetadata(null, OnItemChanged)
	);

	public object? Item {
		get => GetValue(ItemProperty);
		set => SetValue(ItemProperty, value);
	}

	public TabContentHost() {
		Focusable = false;
		IsTabStop = false;
	}

	private static void OnItemChanged(DependencyObject d, DependencyPropertyChangedEventArgs e) {
		TabContentHost host = (TabContentHost)d;
		host.Content = e.NewValue is TabItemViewModel item ? GetOrCreateView(item) : null;
	}

	private static TabView GetOrCreateView(TabItemViewModel item) {
		if (ViewCache.TryGetValue(item, out TabView? existing)) {
			// 同一个 View 只能有一个逻辑父级：从旧宿主上摘下后再挂到新宿主
			if (existing.Parent is ContentControl oldHost) {
				oldHost.Content = null;
			}
			return existing;
		}

		TabView view = new();
		ViewModelExtensions.SetParameter(view, item);
		ViewModelExtensions.SetParentViewModel(view, item.Owner);
		item.Disposed += () => {
			if (ViewCache.TryGetValue(item, out TabView? cached)) {
				cached.DisposeGrid();
				if (cached.Parent is ContentControl parentHost) {
					parentHost.Content = null;
				}
				ViewCache.Remove(item);
			}
		};
		ViewCache.Add(item, view);
		return view;
	}
}
