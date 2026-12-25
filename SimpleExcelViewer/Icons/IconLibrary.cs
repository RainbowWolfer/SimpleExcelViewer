using System.Windows;
using System.Windows.Media;

namespace RW.Icons;

public enum IconColorMode {
	/// <summary>自动模式：单色图标跟随 Foreground，彩色图标按 SVG 原色（含渐变色）渲染。</summary>
	Auto = 0,

	/// <summary>强制单色模式：所有路径统一按 Foreground 着色。</summary>
	Mono = 1,

	/// <summary>强制原色模式：所有路径按 SVG 自身原始颜色/渐变渲染。</summary>
	Original = 2,
}

public readonly struct ColoredPathLayer(Brush brush, Geometry geometry) {
	public Brush Brush { get; } = brush;
	public Geometry Geometry { get; } = geometry;
}

public static class IconLibrary {
	public const double DefaultPixelSize = 24.0;

	private static readonly Lazy<IconBinaryStore> StoreLazy = new(IconBinaryStore.LoadEmbedded, LazyThreadSafetyMode.ExecutionAndPublication);

	private static Geometry?[]? _monoGeometries;
	private static ColoredPathLayer[]?[]? _coloredLayers;
	private static ImageSource?[]? _images;

	private static IconBinaryStore Store => StoreLazy.Value;

	public static int IconCount => Store.IconCount;
	public static int VariantCount => Store.VariantCount;

	public static void EnsureLoaded() {
		_ = Store;
	}

	private static void EnsureCaches() {
		if (_monoGeometries is not null) {
			return;
		}

		int count = Store.VariantCount;
		Interlocked.CompareExchange(ref _monoGeometries, new Geometry?[count], null);
		Interlocked.CompareExchange(ref _coloredLayers, new ColoredPathLayer[]?[count], null);
		Interlocked.CompareExchange(ref _images, new ImageSource?[count], null);
	}

	public static IReadOnlyList<int> GetAvailableSizes(this IconNameEnum icon) {
		int id = (int)icon;
		if (id <= 0) {
			return [];
		}
		return Store.GetAvailableSizes(id - 1);
	}

	public static int ResolveNativeSize(this IconNameEnum icon, double targetPixelSize) {
		int vIdx = ResolveVariant(icon, targetPixelSize);
		return vIdx < 0 ? 0 : Store.GetVariantSize(vIdx);
	}

	public static Rect GetViewBox(this IconNameEnum icon, IconSizeEnum iconSize = IconSizeEnum.Auto) =>
		GetViewBoxInternal(icon, ResolveTargetPixels(iconSize, DefaultPixelSize));

	public static bool IsColored(this IconNameEnum icon) {
		int id = (int)icon;
		return id > 0 && Store.IsColored(id - 1);
	}

	public static Geometry GetGeometry(this IconNameEnum icon, IconSizeEnum iconSize = IconSizeEnum.Auto) =>
		GetGeometryForPixels(icon, ResolveTargetPixels(iconSize, DefaultPixelSize));

	public static IReadOnlyList<ColoredPathLayer> GetColoredLayers(this IconNameEnum icon, IconSizeEnum iconSize = IconSizeEnum.Auto) =>
		GetColoredLayersForPixels(icon, ResolveTargetPixels(iconSize, DefaultPixelSize));

	public static ImageSource? GetImageSource(this IconNameEnum icon, IconSizeEnum iconSize = IconSizeEnum.Auto) {
		int vIdx = ResolveVariant(icon, ResolveTargetPixels(iconSize, DefaultPixelSize));
		if (vIdx < 0) {
			return null;
		}

		EnsureCaches();
		ImageSource? cached = Volatile.Read(ref _images![vIdx]);
		if (cached is not null) {
			return cached;
		}

		Rect viewBox = Store.GetVariantViewBox(vIdx);
		ColoredPathLayer[] layers = GetOrDecodeColoredLayers(vIdx);
		ImageSource? image = CreateDrawingImage(layers, viewBox);
		Volatile.Write(ref _images![vIdx], image);
		return image;
	}

	public static void Draw(
		DrawingContext? drawingContext,
		IconNameEnum icon,
		Brush? foreground,
		Rect targetRect,
		IconColorMode colorMode = IconColorMode.Auto,
		bool preserveViewBox = true,
		IconSizeEnum iconSize = IconSizeEnum.Auto
	) {
		if (icon == IconNameEnum.Empty || drawingContext is null) {
			return;
		}

		double autoPixels = targetRect.IsEmpty ? DefaultPixelSize : Math.Min(targetRect.Width, targetRect.Height);
		double targetPixels = ResolveTargetPixels(iconSize, autoPixels);
		int vIdx = ResolveVariant(icon, targetPixels);
		if (vIdx < 0) {
			return;
		}

		bool drawOriginal = colorMode == IconColorMode.Original
			|| (colorMode == IconColorMode.Auto && Store.IsColored((int)icon - 1));

		Rect viewBox = Store.GetVariantViewBox(vIdx);
		if (drawOriginal) {
			DrawColored(drawingContext, GetOrDecodeColoredLayers(vIdx), viewBox, targetRect, preserveViewBox);
		} else {
			if (foreground is null) {
				return;
			}
			Draw(drawingContext, GetOrDecodeMonoGeometry(vIdx), viewBox, foreground, targetRect, preserveViewBox);
		}
	}

	public static void Draw(
		DrawingContext? drawingContext,
		Geometry? geometry,
		Rect viewBox,
		Brush? foreground,
		Rect targetRect,
		bool preserveViewBox = true
	) {
		if (drawingContext is null || geometry is null || geometry == Geometry.Empty || foreground is null) {
			return;
		}

		Rect sourceBox = ResolveSourceBox(viewBox, geometry.Bounds, preserveViewBox);
		if (!TryComputeTransform(sourceBox, targetRect, out MatrixTransform? transform) || transform is null) {
			return;
		}

		drawingContext.PushTransform(transform);
		drawingContext.DrawGeometry(foreground, null, geometry);
		drawingContext.Pop();
	}

	public static void DrawColored(
		DrawingContext? drawingContext,
		IReadOnlyList<ColoredPathLayer>? layers,
		Rect viewBox,
		Rect targetRect,
		bool preserveViewBox = true
	) {
		if (drawingContext is null || layers is null || layers.Count == 0) {
			return;
		}

		Rect contentBounds = Rect.Empty;
		if (!preserveViewBox || viewBox.IsEmpty || viewBox.Width <= 0 || viewBox.Height <= 0) {
			for (int i = 0; i < layers.Count; i++) {
				Rect b = layers[i].Geometry?.Bounds ?? Rect.Empty;
				if (!b.IsEmpty) {
					contentBounds.Union(b);
				}
			}
		}

		Rect sourceBox = ResolveSourceBox(viewBox, contentBounds, preserveViewBox);
		if (!TryComputeTransform(sourceBox, targetRect, out MatrixTransform? transform) || transform is null) {
			return;
		}

		drawingContext.PushTransform(transform);
		for (int i = 0; i < layers.Count; i++) {
			ColoredPathLayer layer = layers[i];
			if (layer.Geometry is not null && layer.Brush is not null) {
				drawingContext.DrawGeometry(layer.Brush, null, layer.Geometry);
			}
		}
		drawingContext.Pop();
	}

	public static DrawingImage? CreateDrawingImage(IReadOnlyList<ColoredPathLayer>? layers, Rect viewBox) {
		if (layers is null || layers.Count == 0 || viewBox.IsEmpty || viewBox.Width <= 0 || viewBox.Height <= 0) {
			return null;
		}

		RectangleGeometry frame = new(viewBox);
		frame.Freeze();

		DrawingGroup group = new() {
			ClipGeometry = frame,
		};
		group.Children.Add(new GeometryDrawing {
			Brush = Brushes.Transparent,
			Geometry = frame,
		});

		for (int i = 0; i < layers.Count; i++) {
			group.Children.Add(new GeometryDrawing {
				Brush = layers[i].Brush,
				Geometry = layers[i].Geometry,
			});
		}

		group.Freeze();
		DrawingImage image = new(group);
		image.Freeze();
		return image;
	}

	internal static Rect GetViewBoxInternal(IconNameEnum icon, double targetPixels) {
		int vIdx = ResolveVariant(icon, targetPixels);
		return vIdx < 0 ? Rect.Empty : Store.GetVariantViewBox(vIdx);
	}

	internal static Geometry GetGeometryForPixels(IconNameEnum icon, double targetPixels) {
		int vIdx = ResolveVariant(icon, targetPixels);
		return vIdx < 0 ? Geometry.Empty : GetOrDecodeMonoGeometry(vIdx);
	}

	private static IReadOnlyList<ColoredPathLayer> GetColoredLayersForPixels(IconNameEnum icon, double targetPixels) {
		int vIdx = ResolveVariant(icon, targetPixels);
		return vIdx < 0 ? [] : GetOrDecodeColoredLayers(vIdx);
	}

	private static double ResolveTargetPixels(IconSizeEnum iconSize, double autoPixels) =>
		iconSize == IconSizeEnum.Auto ? (autoPixels > 0 ? autoPixels : DefaultPixelSize) : (double)iconSize;

	private static int ResolveVariant(IconNameEnum icon, double targetPixels) {
		int id = (int)icon;
		if (id <= 0) {
			return -1;
		}
		return Store.ResolveVariantIndex(id - 1, targetPixels);
	}

	private static Geometry GetOrDecodeMonoGeometry(int variantIndex) {
		EnsureCaches();
		Geometry? cached = Volatile.Read(ref _monoGeometries![variantIndex]);
		if (cached is not null) {
			return cached;
		}

		RawIconPath[] rawPaths = Store.DecodeVariantPaths(variantIndex);
		Rect viewBox = Store.GetVariantViewBox(variantIndex);
		Geometry geometry = BuildCombinedGeometry(rawPaths, viewBox);
		Volatile.Write(ref _monoGeometries![variantIndex], geometry);
		return geometry;
	}

	private static ColoredPathLayer[] GetOrDecodeColoredLayers(int variantIndex) {
		EnsureCaches();
		ColoredPathLayer[]? cached = Volatile.Read(ref _coloredLayers![variantIndex]);
		if (cached is not null) {
			return cached;
		}

		RawIconPath[] rawPaths = Store.DecodeVariantPaths(variantIndex);
		ColoredPathLayer[] layers = new ColoredPathLayer[rawPaths.Length];
		for (int i = 0; i < rawPaths.Length; i++) {
			layers[i] = new ColoredPathLayer(
				CreateFrozenBrush(rawPaths[i]),
				BuildSingleGeometry(rawPaths[i])
			);
		}

		Volatile.Write(ref _coloredLayers![variantIndex], layers);
		return layers;
	}

	private static Rect ResolveSourceBox(Rect viewBox, Rect fallbackBounds, bool preserveViewBox) {
		return preserveViewBox && !viewBox.IsEmpty && viewBox.Width > 0 && viewBox.Height > 0
			? viewBox
			: fallbackBounds;
	}

	private static bool TryComputeTransform(Rect sourceBox, Rect targetRect, out MatrixTransform? transform) {
		transform = null;
		if (targetRect.IsEmpty || targetRect.Width <= 0 || targetRect.Height <= 0
			|| sourceBox.IsEmpty || sourceBox.Width <= 0 || sourceBox.Height <= 0) {
			return false;
		}

		double scale = Math.Min(targetRect.Width / sourceBox.Width, targetRect.Height / sourceBox.Height);
		double offsetX = targetRect.X + ((targetRect.Width - (sourceBox.Width * scale)) * 0.5) - (sourceBox.X * scale);
		double offsetY = targetRect.Y + ((targetRect.Height - (sourceBox.Height * scale)) * 0.5) - (sourceBox.Y * scale);

		transform = new MatrixTransform(scale, 0, 0, scale, offsetX, offsetY);
		transform.Freeze();
		return true;
	}

	public static Geometry CombineMonoGeometries(IReadOnlyList<Geometry>? geometries, Rect viewBox) {
		if (geometries is null || geometries.Count == 0) {
			return Geometry.Empty;
		}
		if (geometries.Count == 1) {
			return geometries[0] ?? Geometry.Empty;
		}

		double minSide = !viewBox.IsEmpty && viewBox.Width > 0 && viewBox.Height > 0
			? Math.Min(viewBox.Width, viewBox.Height)
			: DefaultPixelSize;
		double tolerance = Math.Max(1e-4, minSide * 5e-4);

		Geometry? combined = null;
		for (int i = 0; i < geometries.Count; i++) {
			Geometry? geo = geometries[i];
			if (geo is null || geo == Geometry.Empty) {
				continue;
			}

			combined = combined is null
				? geo
				: Geometry.Combine(combined, geo, GeometryCombineMode.Union, Transform.Identity, tolerance, ToleranceType.Absolute);
		}

		if (combined is null) {
			return Geometry.Empty;
		}
		if (!combined.IsFrozen && combined.CanFreeze) {
			combined.Freeze();
		}
		return combined;
	}

	private static Geometry BuildCombinedGeometry(RawIconPath[] rawPaths, Rect viewBox) {
		if (rawPaths.Length == 0) {
			return Geometry.Empty;
		}
		if (rawPaths.Length == 1) {
			return BuildSingleGeometry(rawPaths[0]);
		}

		List<Geometry> geometries = new(rawPaths.Length);
		for (int i = 0; i < rawPaths.Length; i++) {
			Geometry single = BuildSingleGeometry(rawPaths[i]);
			if (single != Geometry.Empty) {
				geometries.Add(single);
			}
		}
		return CombineMonoGeometries(geometries, viewBox);
	}

	private static Geometry BuildSingleGeometry(RawIconPath raw) {
		if (string.IsNullOrWhiteSpace(raw.PathData)) {
			return Geometry.Empty;
		}

		PathGeometry geometry = new() {
			FillRule = raw.FillRule == 1 ? FillRule.EvenOdd : FillRule.Nonzero,
			Figures = PathFigureCollection.Parse(raw.PathData),
		};
		geometry.Freeze();
		return geometry;
	}

	private static Brush CreateFrozenBrush(RawIconPath raw) {
		if (raw.BrushKind == RawBrushKind.Solid || raw.Gradient is null) {
			return CreateFrozenSolidBrush(raw.Argb);
		}

		RawGradientData g = raw.Gradient;
		GradientStopCollection stops = new(g.Stops.Length);
		for (int i = 0; i < g.Stops.Length; i++) {
			stops.Add(new GradientStop(ColorFromArgb(g.Stops[i].Argb), g.Stops[i].Offset));
		}
		stops.Freeze();

		BrushMappingMode mappingMode = g.IsObjectBoundingBox
			? BrushMappingMode.RelativeToBoundingBox
			: BrushMappingMode.Absolute;

		GradientBrush brush;
		if (g.Kind == RawBrushKind.LinearGradient) {
			brush = new LinearGradientBrush(stops) {
				MappingMode = mappingMode,
				StartPoint = new Point(g.P0, g.P1),
				EndPoint = new Point(g.P2, g.P3),
				Opacity = g.Opacity,
			};
		} else {
			brush = new RadialGradientBrush(stops) {
				MappingMode = mappingMode,
				Center = new Point(g.P0, g.P1),
				RadiusX = g.P2,
				RadiusY = g.P2,
				GradientOrigin = new Point(g.P3, g.P4),
				Opacity = g.Opacity,
			};
		}

		if (g.HasTransform) {
			MatrixTransform transform = new(g.M11, g.M12, g.M21, g.M22, g.OffsetX, g.OffsetY);
			transform.Freeze();
			brush.Transform = transform;
		}

		brush.Freeze();
		return brush;
	}

	private static SolidColorBrush CreateFrozenSolidBrush(uint argb) {
		SolidColorBrush brush = new(ColorFromArgb(argb));
		brush.Freeze();
		return brush;
	}

	private static Color ColorFromArgb(uint argb) => Color.FromArgb(
		(byte)((argb >> 24) & 0xFF),
		(byte)((argb >> 16) & 0xFF),
		(byte)((argb >> 8) & 0xFF),
		(byte)(argb & 0xFF)
	);
}
