using System.Windows.Markup;
using System.Windows.Media;

namespace RW.Icons;

/// <summary>
/// XAML 标记扩展：一行直接创建 <see cref="IconView"/> 实例，专门面向 <c>MenuItem.Icon</c>、紧凑行内图标槽等属性写法。
/// 默认 <see cref="FontSize"/> 为 16px（自动命中 16px 锐利像素网格），同时完整保留父级前景色继承。
/// </summary>
[MarkupExtensionReturnType(typeof(IconView))]
public sealed class IconExtension : MarkupExtension {
	public const double DefaultMenuFontSize = 16.0;

	public IconExtension() {
	}

	public IconExtension(IconNameEnum icon) {
		Icon = icon;
	}

	[ConstructorArgument("icon")]
	public IconNameEnum Icon { get; set; }

	public IconSizeEnum IconSize { get; set; } = IconSizeEnum.Auto;

	public double FontSize { get; set; } = DefaultMenuFontSize;

	public Brush? Foreground { get; set; }

	public IconColorMode ColorMode { get; set; } = IconColorMode.Auto;

	public bool PreserveViewBox { get; set; } = true;

	public override object ProvideValue(IServiceProvider? serviceProvider) {
		IconView view = new() {
			Icon = Icon,
			FontSize = FontSize,
		};

		if (IconSize != IconSizeEnum.Auto) {
			view.IconSize = IconSize;
		}
		if (Foreground is not null) {
			view.Foreground = Foreground;
		}
		if (ColorMode != IconColorMode.Auto) {
			view.ColorMode = ColorMode;
		}
		if (!PreserveViewBox) {
			view.PreserveViewBox = false;
		}

		return view;
	}
}

[MarkupExtensionReturnType(typeof(ImageSource))]
public sealed class IconImageExtension : MarkupExtension {
	public IconImageExtension() {
	}

	public IconImageExtension(IconNameEnum icon) {
		Icon = icon;
	}

	[ConstructorArgument("icon")]
	public IconNameEnum Icon { get; set; }

	public IconSizeEnum IconSize { get; set; } = IconSizeEnum.Auto;

	public override object? ProvideValue(IServiceProvider? serviceProvider) => Icon.GetImageSource(IconSize);
}

[MarkupExtensionReturnType(typeof(Geometry))]
public sealed class IconGeometryExtension : MarkupExtension {
	public IconGeometryExtension() {
	}

	public IconGeometryExtension(IconNameEnum icon) {
		Icon = icon;
	}

	[ConstructorArgument("icon")]
	public IconNameEnum Icon { get; set; }

	public IconSizeEnum IconSize { get; set; } = IconSizeEnum.Auto;

	public override object ProvideValue(IServiceProvider? serviceProvider) => Icon.GetGeometry(IconSize);
}
