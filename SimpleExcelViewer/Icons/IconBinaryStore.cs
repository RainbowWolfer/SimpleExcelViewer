using System.IO;
using System.IO.Compression;
using System.Text;
using System.Windows;

namespace RW.Icons;

internal enum RawBrushKind : byte {
	Solid = 0,
	LinearGradient = 1,
	RadialGradient = 2,
}

internal readonly struct RawGradientStop(float offset, uint argb) {
	public readonly float Offset = offset;
	public readonly uint Argb = argb;
}

internal sealed class RawGradientData(
	RawBrushKind kind,
	bool isObjectBoundingBox,
	bool hasTransform,
	float opacity,
	float p0,
	float p1,
	float p2,
	float p3,
	float p4,
	float m11,
	float m12,
	float m21,
	float m22,
	float offsetX,
	float offsetY,
	RawGradientStop[] stops
) {
	public readonly RawBrushKind Kind = kind;
	public readonly bool IsObjectBoundingBox = isObjectBoundingBox;
	public readonly bool HasTransform = hasTransform;
	public readonly float Opacity = opacity;
	public readonly float P0 = p0;
	public readonly float P1 = p1;
	public readonly float P2 = p2;
	public readonly float P3 = p3;
	public readonly float P4 = p4;
	public readonly float M11 = m11;
	public readonly float M12 = m12;
	public readonly float M21 = m21;
	public readonly float M22 = m22;
	public readonly float OffsetX = offsetX;
	public readonly float OffsetY = offsetY;
	public readonly RawGradientStop[] Stops = stops;
}

internal readonly struct RawIconPath(RawBrushKind brushKind, byte fillRule, uint argb, RawGradientData? gradient, string pathData) {
	public readonly RawBrushKind BrushKind = brushKind;
	public readonly byte FillRule = fillRule;
	public readonly uint Argb = argb;
	public readonly RawGradientData? Gradient = gradient;
	public readonly string PathData = pathData;
}

/// <summary>
/// 解压由 RW.Icons.Compiler 编译嵌入本程序集的按需子集 Deflate 紧凑二进制图标库（v3：多光学尺寸 + 线性/径向渐变），
/// 仅包含本项目实际引用的图标变体（约二十余 KB），首次绘制图标时毫秒内完成轻量索引加载。
/// </summary>
internal sealed class IconBinaryStore {
	private const uint ExpectedMagic = 0x42495752; // "RWIB"
	private const ushort ExpectedVersion = 3;
	private const string ResourceName = "RW.Icons.Icons.bin";

	private readonly byte[] _buffer;
	private readonly int[] _iconVariantStarts;
	private readonly ushort[] _iconVariantCounts;
	private readonly ushort[] _iconFlags;
	private readonly byte[] _variantSizes;
	private readonly ushort[] _variantPathCounts;
	private readonly int[] _variantOffsets;
	private readonly Rect[] _variantViewBoxes;

	public int IconCount { get; }
	public int VariantCount { get; }

	private IconBinaryStore(byte[] rawBuffer) {
		_buffer = rawBuffer;
		using MemoryStream ms = new(rawBuffer, writable: false);
		using BinaryReader reader = new(ms, Encoding.UTF8, leaveOpen: true);

		int totalIcons = reader.ReadInt32();
		int totalVariants = reader.ReadInt32();
		IconCount = totalIcons;
		VariantCount = totalVariants;

		_iconVariantStarts = new int[totalIcons];
		_iconVariantCounts = new ushort[totalIcons];
		_iconFlags = new ushort[totalIcons];

		for (int i = 0; i < totalIcons; i++) {
			_iconVariantStarts[i] = reader.ReadInt32();
			_iconVariantCounts[i] = reader.ReadUInt16();
			_iconFlags[i] = reader.ReadUInt16();
		}

		_variantSizes = new byte[totalVariants];
		_variantPathCounts = new ushort[totalVariants];
		_variantOffsets = new int[totalVariants];
		_variantViewBoxes = new Rect[totalVariants];

		for (int v = 0; v < totalVariants; v++) {
			_variantSizes[v] = reader.ReadByte();
			_ = reader.ReadByte(); // reserved
			_variantPathCounts[v] = reader.ReadUInt16();
			_variantOffsets[v] = reader.ReadInt32();
			float x = reader.ReadSingle();
			float y = reader.ReadSingle();
			float w = reader.ReadSingle();
			float h = reader.ReadSingle();
			_variantViewBoxes[v] = new Rect(x, y, w, h);
		}
	}

	public static IconBinaryStore LoadEmbedded() {
		using Stream stream = typeof(IconBinaryStore).Assembly.GetManifestResourceStream(ResourceName)
			?? throw new InvalidDataException($"缺少内嵌图标二进制资源: {ResourceName}");
		using BinaryReader headerReader = new(stream, Encoding.UTF8, leaveOpen: true);
		uint magic = headerReader.ReadUInt32();
		if (magic != ExpectedMagic) {
			throw new InvalidDataException("图标二进制数据头无效。");
		}

		ushort version = headerReader.ReadUInt16();
		if (version != ExpectedVersion) {
			throw new InvalidDataException($"不支持的图标二进制数据版本: {version}");
		}

		int rawLength = headerReader.ReadInt32();
		byte[] rawBuffer = new byte[rawLength];
		using (DeflateStream deflate = new(stream, CompressionMode.Decompress, leaveOpen: true)) {
			int offset = 0;
			while (offset < rawLength) {
				int read = deflate.Read(rawBuffer, offset, rawLength - offset);
				if (read <= 0) {
					throw new EndOfStreamException("解压图标二进制数据时意外到达流末尾。");
				}
				offset += read;
			}
		}

		return new IconBinaryStore(rawBuffer);
	}

	public bool IsColored(int zeroBasedIconIndex) {
		if ((uint)zeroBasedIconIndex >= (uint)IconCount) {
			return false;
		}
		return (_iconFlags[zeroBasedIconIndex] & 1) != 0;
	}

	public int[] GetAvailableSizes(int zeroBasedIconIndex) {
		if ((uint)zeroBasedIconIndex >= (uint)IconCount) {
			return [];
		}

		int start = _iconVariantStarts[zeroBasedIconIndex];
		int count = _iconVariantCounts[zeroBasedIconIndex];
		int[] result = new int[count];
		for (int i = 0; i < count; i++) {
			result[i] = _variantSizes[start + i];
		}
		return result;
	}

	public int ResolveVariantIndex(int zeroBasedIconIndex, double targetPixelSize) {
		if ((uint)zeroBasedIconIndex >= (uint)IconCount) {
			return -1;
		}

		int start = _iconVariantStarts[zeroBasedIconIndex];
		int count = _iconVariantCounts[zeroBasedIconIndex];
		if (count <= 0) {
			return -1;
		}
		if (count == 1) {
			return start;
		}

		double desired = targetPixelSize > 0 ? targetPixelSize : IconLibrary.DefaultPixelSize;
		int bestIndex = start;
		double bestDiff = double.MaxValue;

		for (int i = 0; i < count; i++) {
			int idx = start + i;
			int size = _variantSizes[idx];
			if (size == 0) {
				if (bestDiff == double.MaxValue) {
					bestIndex = idx;
				}
				continue;
			}

			double diff = Math.Abs(size - desired);
			if (diff < bestDiff - 1e-6) {
				bestDiff = diff;
				bestIndex = idx;
			} else if (Math.Abs(diff - bestDiff) <= 1e-6) {
				int bestSize = _variantSizes[bestIndex];
				if ((desired <= 20.0 && size < bestSize) || (desired > 20.0 && size > bestSize)) {
					bestIndex = idx;
				}
			}
		}

		return bestIndex;
	}

	public Rect GetVariantViewBox(int variantIndex) {
		if ((uint)variantIndex >= (uint)VariantCount) {
			return Rect.Empty;
		}
		return _variantViewBoxes[variantIndex];
	}

	public byte GetVariantSize(int variantIndex) {
		if ((uint)variantIndex >= (uint)VariantCount) {
			return 0;
		}
		return _variantSizes[variantIndex];
	}

	public RawIconPath[] DecodeVariantPaths(int variantIndex) {
		if ((uint)variantIndex >= (uint)VariantCount) {
			return [];
		}

		ushort count = _variantPathCounts[variantIndex];
		if (count == 0) {
			return [];
		}

		using MemoryStream ms = new(_buffer, writable: false);
		ms.Position = _variantOffsets[variantIndex];
		using BinaryReader reader = new(ms, Encoding.UTF8, leaveOpen: true);

		RawIconPath[] paths = new RawIconPath[count];
		for (int i = 0; i < count; i++) {
			RawBrushKind brushKind = (RawBrushKind)reader.ReadByte();
			byte flags = reader.ReadByte();
			byte fillRule = (byte)(flags & 0x01);
			bool isObjectBBox = (flags & 0x02) != 0;
			bool hasTransform = (flags & 0x04) != 0;

			if (brushKind == RawBrushKind.Solid) {
				uint argb = reader.ReadUInt32();
				string data = reader.ReadString();
				paths[i] = new RawIconPath(brushKind, fillRule, argb, null, data);
			} else {
				float opacity = reader.ReadSingle();
				float p0 = reader.ReadSingle();
				float p1 = reader.ReadSingle();
				float p2 = reader.ReadSingle();
				float p3 = reader.ReadSingle();
				float p4 = brushKind == RawBrushKind.RadialGradient ? reader.ReadSingle() : 0f;

				float m11 = 1f;
				float m12 = 0f;
				float m21 = 0f;
				float m22 = 1f;
				float ox = 0f;
				float oy = 0f;
				if (hasTransform) {
					m11 = reader.ReadSingle();
					m12 = reader.ReadSingle();
					m21 = reader.ReadSingle();
					m22 = reader.ReadSingle();
					ox = reader.ReadSingle();
					oy = reader.ReadSingle();
				}

				byte stopCount = reader.ReadByte();
				RawGradientStop[] stops = new RawGradientStop[stopCount];
				for (int s = 0; s < stopCount; s++) {
					float stopOffset = reader.ReadSingle();
					uint stopArgb = reader.ReadUInt32();
					stops[s] = new RawGradientStop(stopOffset, stopArgb);
				}

				string data = reader.ReadString();
				RawGradientData grad = new(
					brushKind,
					isObjectBBox,
					hasTransform,
					opacity,
					p0,
					p1,
					p2,
					p3,
					p4,
					m11,
					m12,
					m21,
					m22,
					ox,
					oy,
					stops
				);
				paths[i] = new RawIconPath(brushKind, fillRule, 0, grad, data);
			}
		}

		return paths;
	}
}
