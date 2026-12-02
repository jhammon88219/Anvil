using System;
using System.Collections.Generic;
using CommunityToolkit.Mvvm.ComponentModel;
using Windows.Foundation;

namespace Anvil.Controls.Composites
{
	/// <summary>
	/// NATIVE-MAP (bolt-on): what the native map's radar Inspect readout shows (NativeMapHost.xaml's Inspect layer), set by
	/// MainWindow.NativeMapInspect.cs. Data only: one <see cref="NativeInspectMark"/> per pane, each a readout box and the
	/// mirrored crosshair (radar-inspect.js). The look is the user's option B (2026-12-02): swatch, product tag, value,
	/// and on velocity the fold line.
	/// </summary>
	public sealed class NativeInspectOverlay
	{
		/// <summary>The panes' marks, pane 0 first; always four, a pane not shown keeps its mark hidden.</summary>
		public IReadOnlyList<NativeInspectMark> Marks { get; } =
			new[] { new NativeInspectMark(), new NativeInspectMark(), new NativeInspectMark(), new NativeInspectMark() };

		/// <summary>Hides every mark.</summary>
		public void HideAll()
		{
			foreach (var mark in Marks)
				mark.Hide();
		}
	}

	/// <summary>
	/// One pane's Inspect readout: where the box and the cross sit (pixels in the map view), and the words. The box sits
	/// 14 px down-right of the point and flips left or up where it would cross the pane's edge (radar-inspect.js
	/// positionTip), so it needs its own size, which the view reports through <see cref="BoxSize"/>.
	/// </summary>
	public sealed class NativeInspectMark : ObservableObject
	{
		private const double Offset = 14, CrossHalf = 8.5;

		private bool _boxShown, _crossShown, _hasRaw, _swatchShown;
		private double _boxLeft, _boxTop, _crossLeft, _crossTop;
		private string _tag = "", _main = "", _raw = "", _swatch = "#00000000";
		private Size _boxSize;
		private Point _point;
		private Rect _pane;

		public bool BoxShown { get => _boxShown; private set => SetProperty(ref _boxShown, value); }
		public double BoxLeft { get => _boxLeft; private set => SetProperty(ref _boxLeft, value); }
		public double BoxTop { get => _boxTop; private set => SetProperty(ref _boxTop, value); }

		/// <summary>The mirrored cross (17 px), on the panes the pointer is NOT in; the pointer's own pane has the cursor.</summary>
		public bool CrossShown { get => _crossShown; private set => SetProperty(ref _crossShown, value); }
		public double CrossLeft { get => _crossLeft; private set => SetProperty(ref _crossLeft, value); }
		public double CrossTop { get => _crossTop; private set => SetProperty(ref _crossTop, value); }

		/// <summary>The product's short tag ("REF", "VEL", ...).</summary>
		public string Tag { get => _tag; private set => SetProperty(ref _tag, value); }

		/// <summary>The value line ("47.5 dBZ", "-64 mph (-28.6 m/s)").</summary>
		public string Main { get => _main; private set => SetProperty(ref _main, value); }

		/// <summary>Velocity's fold line ("raw 24 · Nyq 26 · -1 fold"), and whether there is one.</summary>
		public string Raw { get => _raw; private set => SetProperty(ref _raw, value); }
		public bool HasRaw { get => _hasRaw; private set => SetProperty(ref _hasRaw, value); }

		/// <summary>The ramp colour drawn at the point ("#RRGGBB"), and whether it shows (not where nothing is drawn).</summary>
		public string Swatch { get => _swatch; private set => SetProperty(ref _swatch, value); }
		public bool SwatchShown { get => _swatchShown; private set => SetProperty(ref _swatchShown, value); }

		/// <summary>The box's measured size, set by the view; the box is placed again with it.</summary>
		public Size BoxSize
		{
			get => _boxSize;
			set
			{
				if (_boxSize == value) return;
				_boxSize = value;
				PlaceBox();
			}
		}

		/// <summary>
		/// Shows this pane's readout at <paramref name="point"/> inside <paramref name="pane"/>: the box with the words when
		/// there is a value (<paramref name="main"/> not null), the cross when the pointer is in another pane.
		/// </summary>
		public void Show(Point point, Rect pane, bool hovered, string tag, string? main, string? raw, string? swatch)
		{
			_point = point;
			_pane = pane;
			CrossLeft = point.X - CrossHalf;
			CrossTop = point.Y - CrossHalf;
			CrossShown = !hovered;
			Tag = tag;
			Main = main ?? "";
			Raw = raw ?? "";
			HasRaw = raw is not null;
			Swatch = swatch ?? "#00000000";
			SwatchShown = swatch is not null;
			BoxShown = main is not null;
			PlaceBox();
		}

		public void Hide()
		{
			BoxShown = false;
			CrossShown = false;
		}

		private void PlaceBox()
		{
			var x = _point.X + Offset;
			if (x + _boxSize.Width > _pane.Right) x = _point.X - Offset - _boxSize.Width;
			var y = _point.Y + Offset;
			if (y + _boxSize.Height > _pane.Bottom) y = _point.Y - Offset - _boxSize.Height;
			BoxLeft = Math.Max(_pane.Left, x);
			BoxTop = Math.Max(_pane.Top, y);
		}
	}
}
