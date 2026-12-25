using Microsoft.Win32.SafeHandles;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.IO.MemoryMappedFiles;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace SimpleExcelViewer.Models;

/// <summary>
/// 只读大文件虚拟内存映射源：以 FileShare.ReadWrite | FileShare.Delete 非独占映射原始文件，
/// 避免将数百 MB 至数 GB 的文件复制到托管大对象堆（LOH）。
/// 采用缓存行对齐的 64 路分片引用计数保护非托管指针生命周期，保证多核并行读取无伪共享争用，
/// 且在标签页中途关闭时绝不发生先解除映射、后读取指针的访问违例（AccessViolationException）。
/// </summary>
internal unsafe sealed class MemoryMappedByteSource : IDisposable {
	private const int StripeCount = 64;
	private const int StripeHashShift = 26; // 32 - log2(64)

	[StructLayout(LayoutKind.Explicit, Size = 64)]
	private struct ReaderStripe {
		[FieldOffset(0)]
		public int Count;
	}

	private readonly FileStream _stream;
	private readonly MemoryMappedFile _mmf;
	private readonly MemoryMappedViewAccessor _accessor;
	private readonly SafeMemoryMappedViewHandle _viewHandle;
	private readonly ReaderStripe[] _stripes;
	private byte* _basePtr;
	private int _disposed;
	private int _unmapped;

	public long Length { get; }

	private MemoryMappedByteSource(
		FileStream stream,
		MemoryMappedFile mmf,
		MemoryMappedViewAccessor accessor,
		SafeMemoryMappedViewHandle viewHandle,
		byte* basePtr,
		long length
	) {
		_stream = stream;
		_mmf = mmf;
		_accessor = accessor;
		_viewHandle = viewHandle;
		_basePtr = basePtr;
		Length = length;
		_stripes = new ReaderStripe[StripeCount];
	}

	public static bool TryOpen(string filePath, long minBytes, [NotNullWhen(true)] out MemoryMappedByteSource? source) {
		source = null;
		if (!Environment.Is64BitProcess) {
			return false;
		}

		FileStream? stream = null;
		MemoryMappedFile? mmf = null;
		MemoryMappedViewAccessor? accessor = null;
		bool pointerAcquired = false;
		try {
			stream = new FileStream(
				filePath,
				FileMode.Open,
				FileAccess.Read,
				FileShare.ReadWrite | FileShare.Delete,
				bufferSize: 1,
				FileOptions.SequentialScan
			);
			long length = stream.Length;
			if (length <= 0 || length < minBytes) {
				stream.Dispose();
				return false;
			}

			mmf = MemoryMappedFile.CreateFromFile(
				stream,
				mapName: null,
				capacity: 0,
				MemoryMappedFileAccess.Read,
				HandleInheritability.None,
				leaveOpen: false
			);
			accessor = mmf.CreateViewAccessor(0, length, MemoryMappedFileAccess.Read);
			SafeMemoryMappedViewHandle viewHandle = accessor.SafeMemoryMappedViewHandle;
			byte* rawPtr = null;
			viewHandle.AcquirePointer(ref rawPtr);
			pointerAcquired = true;
			if (rawPtr == null) {
				viewHandle.ReleasePointer();
				pointerAcquired = false;
				accessor.Dispose();
				mmf.Dispose();
				return false;
			}

			byte* basePtr = rawPtr + accessor.PointerOffset;
			source = new MemoryMappedByteSource(stream, mmf, accessor, viewHandle, basePtr, length);
			return true;
		} catch {
			if (pointerAcquired && accessor is not null) {
				try {
					accessor.SafeMemoryMappedViewHandle.ReleasePointer();
				} catch {
				}
			}
			accessor?.Dispose();
			mmf?.Dispose();
			stream?.Dispose();
			return false;
		}
	}

	[MethodImpl(MethodImplOptions.AggressiveInlining)]
	public bool TryAcquireSlice(long fileOffset, int length, out ReadOnlySpan<byte> span, out int stripe) {
		if (Volatile.Read(ref _disposed) != 0 || fileOffset < 0 || length < 0 || fileOffset + length > Length) {
			span = default;
			stripe = -1;
			return false;
		}

		int slot = (int)(((uint)Environment.CurrentManagedThreadId * 2654435769u) >> StripeHashShift);
		Interlocked.Increment(ref _stripes[slot].Count);
		if (Volatile.Read(ref _disposed) != 0) {
			Interlocked.Decrement(ref _stripes[slot].Count);
			span = default;
			stripe = -1;
			return false;
		}

		byte* ptr = _basePtr;
		if (ptr == null) {
			Interlocked.Decrement(ref _stripes[slot].Count);
			span = default;
			stripe = -1;
			return false;
		}

		span = new ReadOnlySpan<byte>(ptr + fileOffset, length);
		stripe = slot;
		return true;
	}

	[MethodImpl(MethodImplOptions.AggressiveInlining)]
	public void ReleaseSlice(int stripe) {
		if (stripe >= 0) {
			Interlocked.Decrement(ref _stripes[stripe].Count);
		}
	}

	private bool HasActiveReaders() {
		for (int i = 0; i < StripeCount; i++) {
			if (Volatile.Read(ref _stripes[i].Count) > 0) {
				return true;
			}
		}
		return false;
	}

	public void Dispose() {
		if (Interlocked.Exchange(ref _disposed, 1) != 0) {
			return;
		}

		if (!HasActiveReaders()) {
			UnmapCore();
			return;
		}

		// 若后台工作线程正处于毫秒级切片尾声，先短自旋等待其退出（通常 < 0.5 ms），确保 Dispose 返回后文件句柄立即释放；
		// 超时则转交线程池异步收尾，杜绝任何潜在重入死锁。
		SpinWait spinner = new();
		long deadline = Stopwatch.GetTimestamp() + (Stopwatch.Frequency / 20); // 50 ms
		while (HasActiveReaders()) {
			if (Stopwatch.GetTimestamp() >= deadline) {
				ThreadPool.UnsafeQueueUserWorkItem(static state => ((MemoryMappedByteSource)state!).WaitAndUnmap(), this);
				return;
			}
			spinner.SpinOnce();
		}
		UnmapCore();
	}

	private void WaitAndUnmap() {
		SpinWait spinner = new();
		while (HasActiveReaders()) {
			spinner.SpinOnce();
		}
		UnmapCore();
	}

	private void UnmapCore() {
		if (Interlocked.Exchange(ref _unmapped, 1) != 0) {
			return;
		}
		_basePtr = null;
		try {
			_viewHandle.ReleasePointer();
		} catch {
		}
		try {
			_accessor.Dispose();
		} catch {
		}
		try {
			_mmf.Dispose();
		} catch {
		}
		try {
			_stream.Dispose();
		} catch {
		}
	}
}
