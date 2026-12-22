using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Runtime;

namespace System.Windows.Media.Imaging;

internal enum ReadWriteMode {
	ReadOnly,
	ReadWrite,
}

internal readonly unsafe struct BitmapContext : IDisposable {
	private readonly WriteableBitmap _writeableBitmap;
	private readonly ReadWriteMode _mode;
	private readonly int _pixelWidth;
	private readonly int _pixelHeight;
	private readonly int _length;
	private readonly int* _backBuffer;

	private static readonly IDictionary<WriteableBitmap, int> UpdateCountByBmp = new ConcurrentDictionary<WriteableBitmap, int>();

	public WriteableBitmap WriteableBitmap => _writeableBitmap;
	public int Width => _pixelWidth;
	public int Height => _pixelHeight;

	public BitmapContext(WriteableBitmap writeableBitmap)
		: this(writeableBitmap, ReadWriteMode.ReadWrite) {
	}

	public BitmapContext(WriteableBitmap writeableBitmap, ReadWriteMode mode) {
		_writeableBitmap = writeableBitmap;
		_mode = mode;
		_pixelWidth = _writeableBitmap.PixelWidth;
		_pixelHeight = _writeableBitmap.PixelHeight;

		int stridePixels = _writeableBitmap.BackBufferStride / WriteableBitmapExtensions.SizeOfArgb;
		_length = stridePixels * _pixelHeight;

		lock (UpdateCountByBmp) {
			if (!UpdateCountByBmp.TryGetValue(writeableBitmap, out int count)) {
				UpdateCountByBmp.Add(writeableBitmap, 1);
				writeableBitmap.Lock();
			} else {
				UpdateCountByBmp[writeableBitmap] = count + 1;
			}
		}

		_backBuffer = (int*)writeableBitmap.BackBuffer;
	}

	public int* Pixels {
		[TargetedPatchingOptOut("Candidate for inlining across NGen boundaries for performance reasons")]
		get => _backBuffer;
	}

	public PixelFormat Format => _writeableBitmap.Format;

	public int Length => _length;

	[TargetedPatchingOptOut("Candidate for inlining across NGen boundaries for performance reasons")]
	public static void BlockCopy(BitmapContext src, int srcOffset, BitmapContext dest, int destOffset, int count) =>
		NativeMethods.CopyUnmanagedMemory((byte*)src.Pixels, srcOffset, (byte*)dest.Pixels, destOffset, count);

	public void Clear() => NativeMethods.SetUnmanagedMemory(_writeableBitmap.BackBuffer, 0, _writeableBitmap.BackBufferStride * _pixelHeight);

	public void Dispose() {
		int remaining;
		lock (UpdateCountByBmp) {
			remaining = UpdateCountByBmp[_writeableBitmap] - 1;
			if (remaining == 0) {
				UpdateCountByBmp.Remove(_writeableBitmap);
			} else {
				UpdateCountByBmp[_writeableBitmap] = remaining;
			}
		}

		if (remaining == 0) {
			if (_mode == ReadWriteMode.ReadWrite) {
				_writeableBitmap.AddDirtyRect(new Int32Rect(0, 0, _pixelWidth, _pixelHeight));
			}
			_writeableBitmap.Unlock();
		}
	}
}