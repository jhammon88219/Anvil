using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using System;
using System.Collections.Generic;
using System.Linq;
using Anvil.Models;
using Point = Windows.Foundation.Point;

namespace Anvil.Controls.Primitives
{
	/// <summary>
	/// EDGE-HATCH (experimental bolt-on): a cross-hatch band at an edge of the chrome (see the XAML header). The host sets
	/// the size; the lines come from <see cref="EdgeHatchGeometry"/>, rebuilt only when the size or a setting changes.
	/// </summary>
	public sealed partial class EdgeHatch : UserControl
	{
		public EdgeHatch()
		{
			InitializeComponent();
			SizeChanged += (_, _) => Rebuild();
			Loaded += (_, _) => { ApplyInk(); Rebuild(); };
		}

		/// <summary>Which way the band runs from the edge it hangs on.</summary>
		public EdgeHatchDirection Direction
		{
			get => (EdgeHatchDirection)GetValue(DirectionProperty);
			set => SetValue(DirectionProperty, value);
		}
		public static readonly DependencyProperty DirectionProperty =
			DependencyProperty.Register(nameof(Direction), typeof(EdgeHatchDirection), typeof(EdgeHatch),
				new PropertyMetadata(EdgeHatchDirection.Up, (d, _) => ((EdgeHatch)d).Rebuild()));

		/// <summary>The gap between lines along the edge, px.</summary>
		public double Spacing
		{
			get => (double)GetValue(SpacingProperty);
			set => SetValue(SpacingProperty, value);
		}
		public static readonly DependencyProperty SpacingProperty =
			DependencyProperty.Register(nameof(Spacing), typeof(double), typeof(EdgeHatch),
				new PropertyMetadata(EdgeHatchSizes.DefaultSpacing, (d, _) => ((EdgeHatch)d).Rebuild()));

		/// <summary>The line thickness, px.</summary>
		public double Weight
		{
			get => (double)GetValue(WeightProperty);
			set => SetValue(WeightProperty, value);
		}
		public static readonly DependencyProperty WeightProperty =
			DependencyProperty.Register(nameof(Weight), typeof(double), typeof(EdgeHatch), new PropertyMetadata(EdgeHatchSizes.DefaultWeight));

		/// <summary>Lines drop out with distance from the edge.</summary>
		public bool Thin
		{
			get => (bool)GetValue(ThinProperty);
			set => SetValue(ThinProperty, value);
		}
		public static readonly DependencyProperty ThinProperty =
			DependencyProperty.Register(nameof(Thin), typeof(bool), typeof(EdgeHatch),
				new PropertyMetadata(true, (d, _) => ((EdgeHatch)d).Rebuild()));

		/// <summary>Lines fade with distance from the edge.</summary>
		public bool Fade
		{
			get => (bool)GetValue(FadeProperty);
			set => SetValue(FadeProperty, value);
		}
		public static readonly DependencyProperty FadeProperty =
			DependencyProperty.Register(nameof(Fade), typeof(bool), typeof(EdgeHatch),
				new PropertyMetadata(true, (d, _) => ((EdgeHatch)d).ApplyInk()));

		/// <summary>The line colour: <c>#RRGGBB</c>, or "" = the surface the band hangs on (<see cref="EdgeHatchColors"/>).</summary>
		public string Ink
		{
			get => (string)GetValue(InkProperty);
			set => SetValue(InkProperty, value);
		}
		public static readonly DependencyProperty InkProperty =
			DependencyProperty.Register(nameof(Ink), typeof(string), typeof(EdgeHatch),
				new PropertyMetadata(EdgeHatchColors.Surface, (d, _) => ((EdgeHatch)d).ApplyInk()));

		/// <summary>The surface the band hangs on is the RAISED one (the tools tier) - the "surface" ink matches it.</summary>
		public bool Raised
		{
			get => (bool)GetValue(RaisedProperty);
			set => SetValue(RaisedProperty, value);
		}
		public static readonly DependencyProperty RaisedProperty =
			DependencyProperty.Register(nameof(Raised), typeof(bool), typeof(EdgeHatch),
				new PropertyMetadata(false, (d, _) => ((EdgeHatch)d).ApplyInk()));

		/// <summary>The lines' opacity, 0-1 (the user's; the canvas carries the themed strength on top).</summary>
		public double LineOpacity
		{
			get => (double)GetValue(LineOpacityProperty);
			set => SetValue(LineOpacityProperty, value);
		}
		public static readonly DependencyProperty LineOpacityProperty =
			DependencyProperty.Register(nameof(LineOpacity), typeof(double), typeof(EdgeHatch), new PropertyMetadata(1.0));

		/// <summary>Draw the DOT-MATRIX pattern (<see cref="EdgeHatchGeometry.BuildDots"/>) instead of crossing lines.</summary>
		public bool Dots
		{
			get => (bool)GetValue(DotsProperty);
			set => SetValue(DotsProperty, value);
		}
		public static readonly DependencyProperty DotsProperty =
			DependencyProperty.Register(nameof(Dots), typeof(bool), typeof(EdgeHatch),
				new PropertyMetadata(false, (d, _) => ((EdgeHatch)d).Rebuild()));

		/// <summary>THE MAP FRAME: cut the band's START at 45 deg so it TURNS into the neighbouring side (EdgeMitre). START =
		/// the left end for Up/Down, the top for Right, the bottom for Left.</summary>
		public bool MitreStart
		{
			get => (bool)GetValue(MitreStartProperty);
			set => SetValue(MitreStartProperty, value);
		}
		public static readonly DependencyProperty MitreStartProperty =
			DependencyProperty.Register(nameof(MitreStart), typeof(bool), typeof(EdgeHatch),
				new PropertyMetadata(false, (d, _) => ((EdgeHatch)d).Rebuild()));

		/// <summary>As <see cref="MitreStart"/>, for the band's other end.</summary>
		public bool MitreEnd
		{
			get => (bool)GetValue(MitreEndProperty);
			set => SetValue(MitreEndProperty, value);
		}
		public static readonly DependencyProperty MitreEndProperty =
			DependencyProperty.Register(nameof(MitreEnd), typeof(bool), typeof(EdgeHatch),
				new PropertyMetadata(false, (d, _) => ((EdgeHatch)d).Rebuild()));

		/// <summary>x:Bind: a dot is a near-zero segment, round-capped into a circle; lines stay flat-ended.</summary>
		public PenLineCap Cap(bool dots) => dots ? PenLineCap.Round : PenLineCap.Flat;

		// Not templated, so GoToState lands before Loaded too.
		private void ApplyInk()
		{
			var hex = EdgeHatchColors.Normalize(Ink);
			if (hex == EdgeHatchColors.Surface)
			{
				// The THEMED surface colour: a VisualState setter (never a theme brush resolved here). Drop any chosen
				// colour's local brush first.
				EdgeHatchPath.ClearValue(Shape.StrokeProperty);
				VisualStateManager.GoToState(this, (Raised ? "Raised" : "Surface") + (Fade ? "Fade" : "Solid"), false);
				return;
			}

			// A CHOSEN colour - DATA, a literal brush from the hex (the ColorSwatchPicker rule). It fades to its own clear
			// twin (never through black), along the Up-laid geometry, like the state brushes.
			VisualStateManager.GoToState(this, "ChosenInk", false);
			var ink = Microsoft.UI.ColorHelper.FromArgb(0xFF, Hex(hex, 1), Hex(hex, 3), Hex(hex, 5));
			EdgeHatchPath.Stroke = !Fade
				? new SolidColorBrush(ink)
				: new LinearGradientBrush
				{
					StartPoint = new Point(0, 1),
					EndPoint = new Point(0, 0),
					GradientStops =
					{
						new GradientStop { Offset = 0, Color = ink },
						new GradientStop { Offset = 1, Color = Microsoft.UI.ColorHelper.FromArgb(0, ink.R, ink.G, ink.B) },
					},
				};
		}

		private static byte Hex(string hex, int at) =>
			byte.Parse(hex.AsSpan(at, 2), System.Globalization.NumberStyles.HexNumber, System.Globalization.CultureInfo.InvariantCulture);

		// The live geometry and, for each of its figures in order, the figure's furthest x along the band (ascending), so a
		// LENGTH change only redoes the band's END: see Rebuild.
		private PathGeometry? _geometry;
		private readonly List<double> _figureEndX = new();
		private (EdgeHatchDirection Direction, double Depth, double Spacing, bool Thin, bool Dots, bool MitreStart, bool MitreEnd) _builtKey;
		private double _builtLength;

		// COMPUTED GEOMETRY (the allowed exception - the Path itself is declared in XAML). Laid out UP (edge along the
		// bottom), then turned for Right / Left, so the declared gradient brushes fade the right way in every direction.
		// Important: ONLY THE END IS REBUILT WHEN ONLY THE LENGTH CHANGES (2026-12-10). Dragging a temporal pane's edge
		// resizes the map frame's top and bottom bands every step; rebuilding all ~2000 dots each time froze the UI for
		// ~300 ms a step. A dot or line's place along the band never depends on the length; only clipping at x = length
		// and the END mitre (which reaches in by the depth) do. So figures ending before (shorter length - depth) are kept,
		// and only the ones past that are removed and re-added. Anything else that changes (depth, spacing, pattern,
		// mitres, direction) rebuilds the whole band.
		private void Rebuild()
		{
			double w = ActualWidth, h = ActualHeight;
			if (w <= 0 || h <= 0) { EdgeHatchPath.Data = null; _geometry = null; return; }
			bool across = Direction is EdgeHatchDirection.Up or EdgeHatchDirection.Down;
			double length = across ? w : h, depth = across ? h : w;

			var started = System.Diagnostics.Stopwatch.GetTimestamp(); // drag smoothness hunt (2026-12-10, temporary)
			int added = 0;
			var segments = EdgeMitre.Clip(
				Dots ? EdgeHatchGeometry.BuildDots(length, depth, Spacing, Thin) : EdgeHatchGeometry.Build(length, depth, Spacing, Thin),
				length, MitreStart, MitreEnd);
			var ordered = segments.OrderBy(s => Math.Max(s.X1, s.X2)).ToList();

			var key = (Direction, depth, Spacing, Thin, Dots, MitreStart, MitreEnd);
			double keepBefore;
			if (_geometry is null || key != _builtKey || !ReferenceEquals(EdgeHatchPath.Data, _geometry))
			{
				_geometry = new PathGeometry();
				_figureEndX.Clear();
				keepBefore = double.NegativeInfinity;
			}
			else
			{
				// One px of slack so a segment sitting exactly on the line is redone rather than wrongly kept.
				keepBefore = Math.Min(_builtLength, length) - depth - 1;
				var figures = _geometry.Figures;
				while (_figureEndX.Count > 0 && _figureEndX[^1] >= keepBefore)
				{
					figures.RemoveAt(figures.Count - 1);
					_figureEndX.RemoveAt(_figureEndX.Count - 1);
				}
			}

			foreach (var s in ordered)
			{
				var endX = Math.Max(s.X1, s.X2);
				if (endX < keepBefore) { continue; }
				var figure = new PathFigure { StartPoint = new Point(s.X1, depth - s.Y1), IsClosed = false, IsFilled = false };
				figure.Segments.Add(new LineSegment { Point = new Point(s.X2, depth - s.Y2) });
				_geometry.Figures.Add(figure);
				_figureEndX.Add(endX);
				added++;
			}
			_builtKey = key;
			_builtLength = length;
			if (!ReferenceEquals(EdgeHatchPath.Data, _geometry)) { EdgeHatchPath.Data = _geometry; }
			Anvil.Services.RadarDiagnostics.Log("ui", "hatch.rebuild", ("dir", Direction.ToString()),
				("ms", Math.Round(System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds, 2)),
				("added", added), ("figures", _figureEndX.Count));
			EdgeHatchPath.RenderTransform = Direction switch
			{
				// Up (x, y) -> Right: (depth - y, x) - the bottom edge becomes the left edge.
				EdgeHatchDirection.Right => new MatrixTransform { Matrix = new Matrix { M11 = 0, M12 = 1, M21 = -1, M22 = 0, OffsetX = depth, OffsetY = 0 } },
				// Up (x, y) -> Left: (y, length - x) - the bottom edge becomes the right edge.
				EdgeHatchDirection.Left => new MatrixTransform { Matrix = new Matrix { M11 = 0, M12 = -1, M21 = 1, M22 = 0, OffsetX = 0, OffsetY = length } },
				// Up (x, y) -> Down: (x, depth - y) - the bottom edge becomes the top edge (under a pane header).
				EdgeHatchDirection.Down => new MatrixTransform { Matrix = new Matrix { M11 = 1, M12 = 0, M21 = 0, M22 = -1, OffsetX = 0, OffsetY = depth } },
				_ => null,
			};
		}
	}
}
