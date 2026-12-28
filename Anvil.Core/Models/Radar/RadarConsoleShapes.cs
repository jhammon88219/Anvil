namespace Anvil.Models
{
	/// <summary>How the radar console's parts are placed. Each is a visual state of RadarConsoleLayout (App), by the same name.</summary>
	public enum RadarConsoleShape
	{
		/// <summary>One line with everything, and the widest scrubber.</summary>
		LineWidest,

		/// <summary>One line with everything.</summary>
		LineWide,

		/// <summary>One line without the scan line.</summary>
		Line,

		/// <summary>One line: time, scrubber, the three buttons.</summary>
		LineShort,

		/// <summary>One line: time, scrubber, play.</summary>
		LineLeast,

		/// <summary>Time, age and the buttons; the scrubber with count and check under them.</summary>
		TwoRows,

		/// <summary>Time, age, count and check; the scrubber; the buttons and the scan line.</summary>
		ThreeRows,

		/// <summary>The same, with the loop's first and last times under the scrubber.</summary>
		FourRows,

		/// <summary>Too narrow for that: time and age; the scrubber; the buttons, count and check.</summary>
		NarrowThreeRows,

		/// <summary>The same, and the scan line under it.</summary>
		NarrowFourRows,

		/// <summary>The same, with the loop's first and last times under the scrubber.</summary>
		NarrowFiveRows,
	}

	/// <summary>
	/// Picks the radar console's shape for the room its view has (canvas row 20, 2026-12-28): the height gives the rows, and what has to
	/// stay on one line shows as much as its width takes.
	/// </summary>
	public static class RadarConsoleShapes
	{
		// Sizes come from the section's share of the window, so one meant to fit exactly can be a hair too small.
		private const double Slack = 1;

		// The heights of the rows, as RadarConsoleLayout.xaml has them.
		private const double Clock = 32, Scrubber = 22, Ends = 18, Buttons = 32, Facts = 24;

		private const double Two = 62, Three = Clock + Scrubber + Buttons, Four = Three + Ends;
		private const double NarrowFour = Three + Facts, NarrowFive = NarrowFour + Ends;

		// The buttons and the scan line go beside each other from this width on.
		private const double NarrowUnder = 318;

		// The narrowest each kind of line works at.
		private const double WidestFrom = 1360, WideFrom = 1075, LineFrom = 575, ShortFrom = 275;

		/// <param name="width">How wide the view is.</param>
		/// <param name="height">How high.</param>
		/// <param name="isStrip">The section has no title row (DragDock's strip): one line, whatever the height.</param>
		public static RadarConsoleShape For(double width, double height, bool isStrip)
		{
			height += Slack;
			if (!isStrip)
			{
				if (width < NarrowUnder)
				{
					if (height >= NarrowFive) return RadarConsoleShape.NarrowFiveRows;
					if (height >= NarrowFour) return RadarConsoleShape.NarrowFourRows;
					if (height >= Three) return RadarConsoleShape.NarrowThreeRows;
				}
				else
				{
					if (height >= Four) return RadarConsoleShape.FourRows;
					if (height >= Three) return RadarConsoleShape.ThreeRows;
					// Wider, one line already has what two rows would show.
					if (height >= Two && width < LineFrom) return RadarConsoleShape.TwoRows;
				}
			}
			return width switch
			{
				>= WidestFrom => RadarConsoleShape.LineWidest,
				>= WideFrom => RadarConsoleShape.LineWide,
				>= LineFrom => RadarConsoleShape.Line,
				>= ShortFrom => RadarConsoleShape.LineShort,
				_ => RadarConsoleShape.LineLeast,
			};
		}

		/// <summary>The loop's first time, cut from <c>RadarViewModel.RadarLoopSpanText</c> ("12:36 PM - 1:12 PM, 10 frames", with its own
		/// signs). Empty until it is known. Read from there because the frames' times themselves are the sealed engine's.</summary>
		public static string FirstTime(string loopSpan)
		{
			int end = loopSpan.IndexOf(" \u2013 ", System.StringComparison.Ordinal);
			return end > 0 && loopSpan[..end] is var first && first != "\u2014" ? first : string.Empty;
		}
	}
}
