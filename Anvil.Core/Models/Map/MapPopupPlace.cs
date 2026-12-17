using System;

namespace Anvil.Models
{
	/// <summary>
	/// Where a map card opens: above what it is about, or, when part of it would be cut off there, beside it (with a line, as
	/// if the user had dragged it there). Plain geometry in the map view's pixels, for the map host.
	/// </summary>
	public static class MapPopupPlace
	{
		// Between the card and the warning's outline (or the dot): enough for the line to be seen.
		private const double Gap = 28;

		// What is kept clear round the clicked spot: a dot and its ring.
		private const double SpotRadius = 10;

		/// <summary>Whether a card lies wholly on the part of the map nothing covers.</summary>
		public static bool Fits(ScreenBox card, ScreenBox openMap) =>
			card.Left >= openMap.Left && card.Right <= openMap.Right && card.Top >= openMap.Top && card.Bottom <= openMap.Bottom;

		/// <summary>The card's top left beside the warning, on the side with more map, its middle level with the clicked spot
		/// where that fits. A warning too wide to leave room for it is covered in part: the card then goes beside the spot.</summary>
		/// <param name="outline">The box round the warning's outline; null for a dot.</param>
		public static (double Left, double Top) Beside(ScreenBox? outline, (double X, double Y) spot, double width, double height,
			ScreenBox openMap)
		{
			var clear = outline is { } box && Math.Max(openMap.Right - box.Right, box.Left - openMap.Left) >= width + Gap
				? box
				: new ScreenBox(spot.X - SpotRadius, spot.Y - SpotRadius, spot.X + SpotRadius, spot.Y + SpotRadius);
			var goesRight = openMap.Right - clear.Right >= clear.Left - openMap.Left;
			var left = goesRight ? clear.Right + Gap : clear.Left - Gap - width;
			return (Clamp(left, openMap.Left, openMap.Right - width), Clamp(spot.Y - height / 2, openMap.Top, openMap.Bottom - height));
		}

		// A card bigger than the map keeps its top left on it.
		private static double Clamp(double value, double least, double most) => Math.Max(least, Math.Min(value, most));
	}
}
