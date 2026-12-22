#region Header
//
//   Project:           WriteableBitmapEx - WriteableBitmap extensions
//   Description:       Collection of transformation extension methods for the WriteableBitmap class.
//
//   Changed by:        $Author$
//   Changed on:        $Date$
//   Changed in:        $Revision$
//   Project:           $URL$
//   Id:                $Id$
//
//
//   Copyright ?2009-2015 Rene Schulte and WriteableBitmapEx Contributors
//
//   This code is open source. Please read the License.txt for details. No worries, we won't sue you! ;)
//
#endregion


namespace System.Windows.Media.Imaging;

/// <summary>
/// Collection of transformation extension methods for the WriteableBitmap class.
/// </summary>
internal static unsafe partial class WriteableBitmapExtensions
{
	#region Methods

	#region Crop

	/// <summary>
	/// Creates a new cropped WriteableBitmap.
	/// </summary>
	/// <param name="bmp">The WriteableBitmap.</param>
	/// <param name="x">The x coordinate of the rectangle that defines the crop region.</param>
	/// <param name="y">The y coordinate of the rectangle that defines the crop region.</param>
	/// <param name="width">The width of the rectangle that defines the crop region.</param>
	/// <param name="height">The height of the rectangle that defines the crop region.</param>
	/// <returns>A new WriteableBitmap that is a cropped version of the input.</returns>
	public static WriteableBitmap Crop(this WriteableBitmap bmp, int x, int y, int width, int height)
	{
		using BitmapContext srcContext = bmp.GetBitmapContext();
		int srcWidth = srcContext.Width;
		int srcHeight = srcContext.Height;

		WriteableBitmap result = BitmapFactory.New(width, height);

		if (x < 0)
		{
			x = 0;
		}

		if (y < 0)
		{
			y = 0;
		}

		// If the rectangle is completely out of the bitmap
		if (x > srcWidth || y > srcHeight)
		{
			return result;
		}

		// Clamp to boundaries
		int copyWidth = (x + width) > srcWidth ? srcWidth - x : width;
		int copyHeight = (y + height) > srcHeight ? srcHeight - y : height;

		// Copy the pixels line by line using fast BlockCopy
		using BitmapContext destContext = result.GetBitmapContext();
		for (int line = 0; line < copyHeight; line++)
		{
			int srcOff = (((y + line) * srcWidth) + x) * SizeOfArgb;
			int dstOff = line * width * SizeOfArgb;
			BitmapContext.BlockCopy(srcContext, srcOff, destContext, dstOff, copyWidth * SizeOfArgb);
		}

		return result;
	}
	/// <summary>
	/// Creates a new cropped WriteableBitmap.
	/// </summary>
	/// <param name="bmp">The WriteableBitmap.</param>
	/// <param name="region">The rectangle that defines the crop region.</param>
	/// <returns>A new WriteableBitmap that is a cropped version of the input.</returns>
	public static WriteableBitmap Crop(this WriteableBitmap bmp, Rect region) => bmp.Crop((int)region.X, (int)region.Y, (int)region.Width, (int)region.Height);

	#endregion

	#endregion
}
