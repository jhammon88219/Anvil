using System;

namespace Anvil.Models
{
	/// <summary>How a map pane's row in Products and Tilts is drawn (ProductsAndTiltsRow).</summary>
	public enum ProductsAndTiltsForm
	{
		/// <summary>One key that says the product and tilt, and opens the lists of both.</summary>
		Key,

		/// <summary>Both pickers in one box, one line high.</summary>
		Line,

		/// <summary>Both pickers on a card, with the color scale as its bottom edge.</summary>
		Card,
	}

	/// <summary>What the Products and Tilts section shows: the form of its rows, and how many go side by side.</summary>
	/// <param name="Form">Every row's form.</param>
	/// <param name="Across">How many rows go side by side.</param>
	/// <param name="IsNamed">A line has room for "Pane 1" beside the mark. A card always has it, a key never.</param>
	/// <param name="HasScale">A line has its color scale, along its bottom edge. A card always has it, a key never.</param>
	/// <param name="HasTilt">A key has room for the tilt after the product.</param>
	public sealed record ProductsAndTiltsLayout(ProductsAndTiltsForm Form, int Across, bool IsNamed = false, bool HasScale = false, bool HasTilt = true)
	{
		// Sizes come from the section's share of the window, so one meant to fit exactly can be a hair too small.
		private const double Slack = 1;

		// What the view keeps free at its sides (ProductsAndTilts): in a section, and in a strip.
		private const double SectionSides = 30, StripSides = 10;

		/// <summary>The room between rows side by side, by form, and between rows one under the other.</summary>
		public const double KeyGap = 4, Gap = 8, RowGap = 4;

		/// <summary>How high a card is (less its notice), and a line or a key.</summary>
		public const double CardHeight = 42, LineHeight = 28;

		// What a row's words and pickers need. The tilt is the widest there is, "19.5°".
		private const double CardFrom = 234, LineFrom = 166, NamedFrom = 220, KeyTiltFrom = 80;

		// A strip of 960 px less its grip and frame (25), and a section less its frame.
		private const double StripScaleFrom = 935, ScaleFrom = 958;

		// What a section keeps free under its rows.
		private const double Foot = 5;

		/// <summary>Picks it for the room the view has (canvas row 24, 2026-12-29).</summary>
		/// <param name="width">How wide the view is.</param>
		/// <param name="height">How high.</param>
		/// <param name="isStrip">The section has no title row (DragDock's strip): one line, whatever the height.</param>
		/// <param name="panes">How many map panes are up: 1, 2 or 4.</param>
		public static ProductsAndTiltsLayout For(double width, double height, bool isStrip, int panes)
		{
			panes = Math.Max(1, panes);
			var inner = width - (isStrip ? StripSides : SectionSides);
			double Cell(int across, double gap) => (inner - gap * (across - 1)) / across;
			bool Fits(int across, double rowHeight)
			{
				var rows = (panes + across - 1) / across;
				return height + Slack >= rows * rowHeight + (rows - 1) * RowGap + Foot;
			}

			if (!isStrip)
			{
				// Side by side first: that leaves the most room for the map.
				for (var across = panes; across >= 1; across /= 2)
				{
					if ((across == 1 || Cell(across, Gap) >= CardFrom) && Fits(across, CardHeight)) { return new(ProductsAndTiltsForm.Card, across, true, true); }
				}
				// No room for cards: a line each if they fit, else two by two. Not where one line has room for every name: more lines say no more.
				for (var across = 1; across < panes && Cell(panes, Gap) < NamedFrom; across *= 2)
				{
					if (Cell(across, Gap) >= LineFrom && Fits(across, LineHeight)) { return Line(across); }
				}
			}
			return panes == 1 || Cell(panes, Gap) >= LineFrom
				? Line(panes)
				: new(ProductsAndTiltsForm.Key, panes, HasTilt: Cell(panes, KeyGap) >= KeyTiltFrom);

			ProductsAndTiltsLayout Line(int across) => new(ProductsAndTiltsForm.Line, across, Cell(across, Gap) >= NamedFrom,
				width + Slack >= (isStrip ? StripScaleFrom : ScaleFrom));
		}

		/// <summary>The room between rows side by side.</summary>
		public double ColumnGap => Form == ProductsAndTiltsForm.Key ? KeyGap : Gap;
	}
}
