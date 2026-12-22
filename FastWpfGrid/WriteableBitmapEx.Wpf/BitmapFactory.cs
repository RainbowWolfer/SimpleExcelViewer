#region Header
//
//   Project:           WriteableBitmapEx - WriteableBitmap extensions
//   Description:       Collection of extension methods for the WriteableBitmap class.
//
//   Changed by:        $Author$
//   Changed on:        $Date$
//   Changed in:        $Revision$
//   Project:           $URL$
//   Id:                $Id$
//
//
//   Copyright © 2009-2015 Rene Schulte and WriteableBitmapEx Contributors
//
//   This code is open source. Please read the License.txt for details. No worries, we won't sue you! ;)
//
#endregion

namespace System.Windows.Media.Imaging;

/// <summary>
/// Cross-platform factory for WriteableBitmaps
/// </summary>
internal static class BitmapFactory
{
	/// <summary>
	/// Creates a new WriteableBitmap of the specified width and height
	/// </summary>
	/// <remarks>For WPF the default DPI is 96x96 and PixelFormat is Pbgra32</remarks>
	/// <param name="pixelWidth"></param>
	/// <param name="pixelHeight"></param>
	/// <returns></returns>
	public static WriteableBitmap New(int pixelWidth, int pixelHeight)
	{
		if (pixelHeight < 1)
		{
			pixelHeight = 1;
		}

		if (pixelWidth < 1)
		{
			pixelWidth = 1;
		}


		return new WriteableBitmap(pixelWidth, pixelHeight, DpiDetector.DpiXKoef * 96.0, DpiDetector.DpiYKoef * 96.0, PixelFormats.Pbgra32, null);
	}
}