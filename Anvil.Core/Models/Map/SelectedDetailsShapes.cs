using System;

namespace Anvil.Models
{
	/// <summary>What the Selected Details section shows (TemporalPaneSelectedDetailsContent).</summary>
	public enum SelectedDetailsShape
	{
		/// <summary>Not laid out yet.</summary>
		None,

		/// <summary>Nothing selected: a dotted outline with a hint in it.</summary>
		Empty,

		/// <summary>The same with a shorter hint, for one line.</summary>
		EmptyLine,

		/// <summary>The title and its key fact.</summary>
		Line,

		/// <summary>The title, the rest of the heading and the start of the text, in one line.</summary>
		LineWide,

		/// <summary>A warning's heading with both times in one line.</summary>
		ShortHeading,

		/// <summary>A warning's whole heading.</summary>
		Heading,

		/// <summary>The heading, and the facts and text under it, which scroll.</summary>
		Text,

		/// <summary>The facts and text to the right of the heading.</summary>
		Beside,
	}

	/// <summary>Picks what Selected Details shows for the room its view has (canvas row 23, 2026-12-29).</summary>
	public static class SelectedDetailsShapes
	{
		// Sizes come from the section's share of the window, so one meant to fit exactly can be a hair too small.
		private const double Slack = 1;

		// A section of 96, 110 and 150 px, less its title row and frame (33). 150 = the heading and two lines of text.
		private const double ShortHeadingFrom = 63, HeadingFrom = 77, TextFrom = 117;

		// A strip of 640 px less its grip and frame (25), and a section less its frame.
		private const double StripWideFrom = 615, WideFrom = 638;

		/// <summary>One line of the text. Facts are as high, so whatever is in view is whole lines.</summary>
		public const double TextLine = 16;

		/// <param name="width">How wide the view is.</param>
		/// <param name="height">How high.</param>
		/// <param name="isStrip">The section has no title row (DragDock's strip): one line, whatever the height.</param>
		/// <param name="hasDetails">Something is selected.</param>
		/// <param name="hasBand">It has a hazard's band (a warning, a watch): two more lines of heading. The others get to their facts sooner.</param>
		public static SelectedDetailsShape For(double width, double height, bool isStrip, bool hasDetails, bool hasBand)
		{
			var room = height + Slack;
			var isLine = isStrip || room < ShortHeadingFrom;
			if (!hasDetails) { return isLine ? SelectedDetailsShape.EmptyLine : SelectedDetailsShape.Empty; }
			var isWide = width + Slack >= (isStrip ? StripWideFrom : WideFrom);
			if (isLine) { return isWide ? SelectedDetailsShape.LineWide : SelectedDetailsShape.Line; }
			if (hasBand && room < HeadingFrom) { return SelectedDetailsShape.ShortHeading; }
			if (isWide) { return SelectedDetailsShape.Beside; }
			return hasBand && room < TextFrom ? SelectedDetailsShape.Heading : SelectedDetailsShape.Text;
		}

		/// <summary>How high the text's view is in this much room: whole lines, and never none.</summary>
		public static double WholeLines(double room) => Math.Max(1, Math.Floor((room + Slack) / TextLine)) * TextLine;
	}
}
