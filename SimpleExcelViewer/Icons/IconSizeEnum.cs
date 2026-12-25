namespace RW.Icons;

/// <summary>
/// 图标光学像素网格尺寸选择。
/// 默认 <see cref="Auto"/> 根据控件当前渲染尺寸自动命中该图标最接近的原生像素网格，
/// 也可显式锁定特定像素网格（若目标图标无该档尺寸则自动回退到最接近可用尺寸）。
/// </summary>
public enum IconSizeEnum {
	/// <summary>自动模式：按当前渲染像素尺寸自动匹配最接近的原生像素网格。</summary>
	Auto = 0,
	Size10 = 10,
	Size12 = 12,
	Size16 = 16,
	Size20 = 20,
	Size24 = 24,
	Size28 = 28,
	Size32 = 32,
	Size48 = 48,
}
