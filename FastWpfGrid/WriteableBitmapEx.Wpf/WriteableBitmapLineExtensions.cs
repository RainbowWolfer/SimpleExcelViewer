#region Header
//
//   Project:           WriteableBitmapEx - WriteableBitmap extensions
//   Description:       Collection of draw line extension and helper methods for the WriteableBitmap class.
//
//   Changed by:        $Author: unknown $
//   Changed on:        $Date: 2015-02-24 20:36:41 +0100 (Di, 24 Feb 2015) $
//   Changed in:        $Revision: 112951 $
//   Project:           $URL: https://writeablebitmapex.svn.codeplex.com/svn/trunk/Source/WriteableBitmapEx/WriteableBitmapTransformationExtensions.cs $
//   Id:                $Id: WriteableBitmapTransformationExtensions.cs 112951 2015-02-24 19:36:41Z unknown $
//
//
//   Copyright © 2009-2015 Rene Schulte and WriteableBitmapEx Contributors
//
//   This code is open source. Please read the License.txt for details. No worries, we won't sue you! ;)
//
#endregion

#pragma warning disable CS1572 // XML comment has a param tag, but there is no parameter by that name

namespace System.Windows.Media.Imaging;

internal static unsafe partial class WriteableBitmapExtensions
{

	/// <summary>
	/// Draws a colored line by connecting two points using an optimized DDA.
	/// </summary>
	/// <param name="bmp">The WriteableBitmap.</param>
	/// <param name="x1">The x-coordinate of the start point.</param>
	/// <param name="y1">The y-coordinate of the start point.</param>
	/// <param name="x2">The x-coordinate of the end point.</param>
	/// <param name="y2">The y-coordinate of the end point.</param>
	/// <param name="color">The color for the line.</param>
	public static void DrawLine(this WriteableBitmap bmp, int x1, int y1, int x2, int y2, Color color)
	{
		int col = ConvertColor(color);
		bmp.DrawLine(x1, y1, x2, y2, col);
	}

	/// <summary>
	/// Draws a colored line by connecting two points using an optimized DDA.
	/// </summary>
	/// <param name="bmp">The WriteableBitmap.</param>
	/// <param name="x1">The x-coordinate of the start point.</param>
	/// <param name="y1">The y-coordinate of the start point.</param>
	/// <param name="x2">The x-coordinate of the end point.</param>
	/// <param name="y2">The y-coordinate of the end point.</param>
	/// <param name="color">The color for the line.</param>
	public static void DrawLine(this WriteableBitmap bmp, int x1, int y1, int x2, int y2, int color)
	{
		using BitmapContext context = bmp.GetBitmapContext();
		DrawLine(context, context.Width, context.Height, x1, y1, x2, y2, color);
	}

	/// <summary>
	/// Draws a colored line by connecting two points using an optimized DDA. 
	/// Uses the pixels array and the width directly for best performance.
	/// </summary>
	/// <param name="context">The context containing the pixels as int RGBA value.</param>
	/// <param name="pixelWidth">The width of one scanline in the pixels array.</param>
	/// <param name="pixelHeight">The height of the bitmap.</param>
	/// <param name="x1">The x-coordinate of the start point.</param>
	/// <param name="y1">The y-coordinate of the start point.</param>
	/// <param name="x2">The x-coordinate of the end point.</param>
	/// <param name="y2">The y-coordinate of the end point.</param>
	/// <param name="color">The color for the line.</param>
	public static void DrawLine(BitmapContext context, int pixelWidth, int pixelHeight, int x1, int y1, int x2, int y2, int color)
	{
		// Perform cohen-sutherland clipping if either point is out of the viewport
		if (!CohenSutherlandLineClip(new Rect(0, 0, pixelWidth, pixelHeight), ref x1, ref y1, ref x2, ref y2))
		{
			return;
		}

		int* pixels = context.Pixels;

		// Distance start and end point
		int dx = x2 - x1;
		int dy = y2 - y1;

		const int PRECISION_SHIFT = 8;

		// Determine slope (absoulte value)
		int lenX, lenY;
		if (dy >= 0)
		{
			lenY = dy;
		}
		else
		{
			lenY = -dy;
		}

		if (dx >= 0)
		{
			lenX = dx;
		}
		else
		{
			lenX = -dx;
		}

		if (lenX > lenY)
		{ // x increases by +/- 1
			if (dx < 0)
			{
				int t = x1;
				x1 = x2;
				x2 = t;
				t = y1;
				y1 = y2;
				y2 = t;
			}

			// Init steps and start
			int incy = (dy << PRECISION_SHIFT) / dx;

			int y1s = y1 << PRECISION_SHIFT;
			int y2s = y2 << PRECISION_SHIFT;
			int hs = pixelHeight << PRECISION_SHIFT;

			if (y1 < y2)
			{
				if (y1 >= pixelHeight || y2 < 0)
				{
					return;
				}
				if (y1s < 0)
				{
					if (incy == 0)
					{
						return;
					}
					int oldy1s = y1s;
					// Find lowest y1s that is greater or equal than 0.
					y1s = incy - 1 + ((y1s + 1) % incy);
					x1 += (y1s - oldy1s) / incy;
				}
				if (y2s >= hs)
				{
					if (incy != 0)
					{
						// Find highest y2s that is less or equal than ws - 1.
						// y2s = y1s + n * incy. Find n.
						y2s = hs - 1 - ((hs - 1 - y1s) % incy);
						x2 = x1 + ((y2s - y1s) / incy);
					}
				}
			}
			else
			{
				if (y2 >= pixelHeight || y1 < 0)
				{
					return;
				}
				if (y1s >= hs)
				{
					if (incy == 0)
					{
						return;
					}
					int oldy1s = y1s;
					// Find highest y1s that is less or equal than ws - 1.
					// y1s = oldy1s + n * incy. Find n.
					y1s = hs - 1 + (incy - ((hs - 1 - oldy1s) % incy));
					x1 += (y1s - oldy1s) / incy;
				}
				if (y2s < 0)
				{
					if (incy != 0)
					{
						// Find lowest y2s that is greater or equal than 0.
						// y2s = y1s + n * incy. Find n.
						y2s = y1s % incy;
						x2 = x1 + ((y2s - y1s) / incy);
					}
				}
			}

			if (x1 < 0)
			{
				y1s -= incy * x1;
				x1 = 0;
			}
			if (x2 >= pixelWidth)
			{
				x2 = pixelWidth - 1;
			}

			int ys = y1s;

			// Walk the line!
			int y = ys >> PRECISION_SHIFT;
			int previousY = y;
			int index = x1 + (y * pixelWidth);
			int k = incy < 0 ? 1 - pixelWidth : 1 + pixelWidth;
			for (int x = x1; x <= x2; ++x)
			{
				pixels[index] = color;
				ys += incy;
				y = ys >> PRECISION_SHIFT;
				if (y != previousY)
				{
					previousY = y;
					index += k;
				}
				else
				{
					++index;
				}
			}
		}
		else
		{
			// Prevent divison by zero
			if (lenY == 0)
			{
				return;
			}
			if (dy < 0)
			{
				int t = x1;
				x1 = x2;
				x2 = t;
				t = y1;
				y1 = y2;
				y2 = t;
			}

			// Init steps and start
			int x1s = x1 << PRECISION_SHIFT;
			int x2s = x2 << PRECISION_SHIFT;
			int ws = pixelWidth << PRECISION_SHIFT;

			int incx = (dx << PRECISION_SHIFT) / dy;

			if (x1 < x2)
			{
				if (x1 >= pixelWidth || x2 < 0)
				{
					return;
				}
				if (x1s < 0)
				{
					if (incx == 0)
					{
						return;
					}
					int oldx1s = x1s;
					// Find lowest x1s that is greater or equal than 0.
					x1s = incx - 1 + ((x1s + 1) % incx);
					y1 += (x1s - oldx1s) / incx;
				}
				if (x2s >= ws)
				{
					if (incx != 0)
					{
						// Find highest x2s that is less or equal than ws - 1.
						// x2s = x1s + n * incx. Find n.
						x2s = ws - 1 - ((ws - 1 - x1s) % incx);
						y2 = y1 + ((x2s - x1s) / incx);
					}
				}
			}
			else
			{
				if (x2 >= pixelWidth || x1 < 0)
				{
					return;
				}
				if (x1s >= ws)
				{
					if (incx == 0)
					{
						return;
					}
					int oldx1s = x1s;
					// Find highest x1s that is less or equal than ws - 1.
					// x1s = oldx1s + n * incx. Find n.
					x1s = ws - 1 + (incx - ((ws - 1 - oldx1s) % incx));
					y1 += (x1s - oldx1s) / incx;
				}
				if (x2s < 0)
				{
					if (incx != 0)
					{
						// Find lowest x2s that is greater or equal than 0.
						// x2s = x1s + n * incx. Find n.
						x2s = x1s % incx;
						y2 = y1 + ((x2s - x1s) / incx);
					}
				}
			}

			if (y1 < 0)
			{
				x1s -= incx * y1;
				y1 = 0;
			}
			if (y2 >= pixelHeight)
			{
				y2 = pixelHeight - 1;
			}

			int index = x1s;
			int indexBaseValue = y1 * pixelWidth;

			// Walk the line!
			int inc = (pixelWidth << PRECISION_SHIFT) + incx;
			for (int y = y1; y <= y2; ++y)
			{
				pixels[indexBaseValue + (index >> PRECISION_SHIFT)] = color;
				index += inc;
			}
		}
	}

	/// <summary>
	/// Bitfields used to partition the space into 9 regions
	/// </summary>
	private const byte INSIDE = 0; // 0000
	private const byte LEFT = 1;   // 0001
	private const byte RIGHT = 2;  // 0010
	private const byte BOTTOM = 4; // 0100
	private const byte TOP = 8;    // 1000

	/// <summary>
	/// Compute the bit code for a point (x, y) using the clip rectangle
	/// bounded diagonally by (xmin, ymin), and (xmax, ymax)
	/// ASSUME THAT xmax , xmin , ymax and ymin are global constants.
	/// </summary>
	/// <param name="extents">The extents.</param>
	/// <param name="x">The x.</param>
	/// <param name="y">The y.</param>
	/// <returns></returns>
	private static byte ComputeOutCode(Rect extents, double x, double y)
	{
		// initialised as being inside of clip window
		byte code = INSIDE;

		if (x < extents.Left)           // to the left of clip window
		{
			code |= LEFT;
		}
		else if (x > extents.Right)     // to the right of clip window
		{
			code |= RIGHT;
		}

		if (y > extents.Bottom)         // below the clip window
		{
			code |= BOTTOM;
		}
		else if (y < extents.Top)       // above the clip window
		{
			code |= TOP;
		}

		return code;
	}

	internal static bool CohenSutherlandLineClip(Rect extents, ref int xi0, ref int yi0, ref int xi1, ref int yi1)
	{
		double x0 = xi0;
		double y0 = yi0;
		double x1 = xi1;
		double y1 = yi1;

		bool isValid = CohenSutherlandLineClip(extents, ref x0, ref y0, ref x1, ref y1);

		// Update the clipped line
		xi0 = (int)x0;
		yi0 = (int)y0;
		xi1 = (int)x1;
		yi1 = (int)y1;

		return isValid;
	}

	/// <summary>
	/// Cohen–Sutherland clipping algorithm clips a line from
	/// P0 = (x0, y0) to P1 = (x1, y1) against a rectangle with 
	/// diagonal from (xmin, ymin) to (xmax, ymax).
	/// </summary>
	/// <remarks>See http://en.wikipedia.org/wiki/Cohen%E2%80%93Sutherland_algorithm for details</remarks>
	/// <returns>a list of two points in the resulting clipped line, or zero</returns>
	internal static bool CohenSutherlandLineClip(Rect extents, ref double x0, ref double y0, ref double x1, ref double y1)
	{
		// compute outcodes for P0, P1, and whatever point lies outside the clip rectangle
		byte outcode0 = ComputeOutCode(extents, x0, y0);
		byte outcode1 = ComputeOutCode(extents, x1, y1);

		// No clipping if both points lie inside viewport
		if (outcode0 == INSIDE && outcode1 == INSIDE)
		{
			return true;
		}

		bool isValid = false;

		while (true)
		{
			// Bitwise OR is 0. Trivially accept and get out of loop
			if ((outcode0 | outcode1) == 0)
			{
				isValid = true;
				break;
			}
			// Bitwise AND is not 0. Trivially reject and get out of loop
			else if ((outcode0 & outcode1) != 0)
			{
				break;
			}
			else
			{
				// failed both tests, so calculate the line segment to clip
				// from an outside point to an intersection with clip edge
				double x, y;

				// At least one endpoint is outside the clip rectangle; pick it.
				byte outcodeOut = (outcode0 != 0) ? outcode0 : outcode1;

				// Now find the intersection point;
				// use formulas y = y0 + slope * (x - x0), x = x0 + (1 / slope) * (y - y0)
				if ((outcodeOut & TOP) != 0)
				{   // point is above the clip rectangle
					x = x0 + ((x1 - x0) * (extents.Top - y0) / (y1 - y0));
					y = extents.Top;
				}
				else if ((outcodeOut & BOTTOM) != 0)
				{ // point is below the clip rectangle
					x = x0 + ((x1 - x0) * (extents.Bottom - y0) / (y1 - y0));
					y = extents.Bottom;
				}
				else if ((outcodeOut & RIGHT) != 0)
				{  // point is to the right of clip rectangle
					y = y0 + ((y1 - y0) * (extents.Right - x0) / (x1 - x0));
					x = extents.Right;
				}
				else if ((outcodeOut & LEFT) != 0)
				{   // point is to the left of clip rectangle
					y = y0 + ((y1 - y0) * (extents.Left - x0) / (x1 - x0));
					x = extents.Left;
				}
				else
				{
					x = double.NaN;
					y = double.NaN;
				}

				// Now we move outside point to intersection point to clip
				// and get ready for next pass.
				if (outcodeOut == outcode0)
				{
					x0 = x;
					y0 = y;
					outcode0 = ComputeOutCode(extents, x0, y0);
				}
				else
				{
					x1 = x;
					y1 = y;
					outcode1 = ComputeOutCode(extents, x1, y1);
				}
			}
		}

		return isValid;
	}
}
