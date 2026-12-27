using Microsoft.UI.Xaml.Media;
using Windows.Foundation;

namespace DragDock.WinUI
{
	/// <summary>
	/// The shape of a section's frame: a round-cornered box, running down around its front tab when it has tabs. Worked out in
	/// code because it follows the tab's place and width; the line that draws it is declared in DockHostCell.xaml,
	/// and in DockFloatingFrame.xaml for a floating window, which has only the tabs' part.
	/// </summary>
	internal static class DockFrame
	{
		private const double Radius = 6;

		/// <summary>How thick the line is at a display scale: a whole number of the screen's own px, so it is sharp at every scale.</summary>
		public static double ThicknessAt(double scale) => Math.Max(1, Math.Round(scale)) / scale;

		/// <summary>The shape, one closed line.</summary>
		/// <param name="body">The section without its tab row.</param>
		/// <param name="tab">Its front tab, whose top is the body's bottom; null = no tabs show.</param>
		public static Geometry Around(Rect body, Rect? tab)
		{
			var figure = new PathFigure { StartPoint = new Point(body.Left + Radius, body.Top), IsClosed = true, IsFilled = false };
			Line(body.Right - Radius, body.Top);
			Corner(body.Right, body.Top + Radius);
			Line(body.Right, body.Bottom - Radius);
			// The tab can be the whole width, or start flush with the body: then that side runs straight down.
			var straightRight = tab is { } t1 && t1.Right > body.Right - 2 * Radius;
			var straightLeft = tab is { } t2 && t2.Left < body.Left + 2 * Radius;
			if (!straightRight) Corner(body.Right - Radius, body.Bottom);
			if (tab is { } front)
			{
				double left = straightLeft ? body.Left : front.Left, right = straightRight ? body.Right : front.Right;
				Line(right, body.Bottom);
				Line(right, front.Bottom - Radius);
				Corner(right - Radius, front.Bottom);
				Line(left + Radius, front.Bottom);
				Corner(left, front.Bottom - Radius);
				Line(left, body.Bottom);
			}
			if (!straightLeft)
			{
				Line(body.Left + Radius, body.Bottom);
				Corner(body.Left, body.Bottom - Radius);
			}
			Line(body.Left, body.Top + Radius);
			Corner(body.Left + Radius, body.Top);
			return new PathGeometry { Figures = { figure } };

			void Line(double x, double y) => figure.Segments.Add(new LineSegment { Point = new Point(x, y) });

			void Corner(double x, double y) => figure.Segments.Add(new ArcSegment
			{
				Point = new Point(x, y),
				Size = new Size(Radius, Radius),
				SweepDirection = SweepDirection.Clockwise,
			});
		}

		/// <summary>The tabs' part alone, for a floating window: a line from side to side, running down around the front tab.</summary>
		/// <param name="width">From one side of the window to the other.</param>
		/// <param name="tab">The front tab; its top is where the line runs.</param>
		/// <param name="scale">The display's scale, to put the line on whole px of the screen.</param>
		public static Geometry Under(double width, Rect tab, double scale)
		{
			double Snap(double at) => Math.Round(at * scale) / scale;
			var near = ThicknessAt(scale) / 2;
			double left = Snap(tab.Left) + near, right = Snap(tab.Right) - near, top = near, bottom = Snap(tab.Bottom) - near;
			var figure = new PathFigure { StartPoint = new Point(0, top), IsFilled = false };
			Line(left, top);
			Line(left, bottom - Radius);
			Corner(left + Radius, bottom);
			Line(right - Radius, bottom);
			Corner(right, bottom - Radius);
			Line(right, top);
			Line(width, top);
			return new PathGeometry { Figures = { figure } };

			void Line(double x, double y) => figure.Segments.Add(new LineSegment { Point = new Point(x, y) });

			void Corner(double x, double y) => figure.Segments.Add(new ArcSegment
			{
				Point = new Point(x, y),
				Size = new Size(Radius, Radius),
				SweepDirection = SweepDirection.Counterclockwise,
			});
		}
	}
}
