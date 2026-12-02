// NATIVE-MAP (bolt-on): RADAR INSPECT on the native map (cutover phase 4, docs/radar-cutover-plan.md), the port of
// radar-inspect.js. While Radar → Inspect is on (ViewModel.Radar.IsInspecting) the pointer is a crosshair, and every
// visible pane shows the value its radar product has at the pointer's place: a readout box beside it (look B: swatch,
// product tag, value, and on velocity the fold line), and on the panes the pointer is not in a mirrored cross. The value
// comes from engine V2's value grids (RadarInspectGrid, built by MainWindow.NativeMapRadar.cs while Inspect is on), so it
// is the painted gate's. Each pane's value also goes to its ramp's notch (RadarViewModel.SetInspectValue), as the page
// posts it. Model-compare panes read nothing (radar-inspect.js skips them).
//
// BACK OUT = delete this file, NativeInspectOverlay.cs, NativeMapHost's Inspect layer and DP, RadarInspect.cs, and the
// Inspect lines in MainWindow.NativeMapRadar.cs.

using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.Linq;
using Anvil.Controls.Composites;
using Anvil.Models;
using Anvil.ViewModels;
using NativeMaps.Core.Cameras;
using NativeMaps.WinUI;
using Windows.Foundation;
using NativeMapView = NativeMaps.WinUI.MapView;

namespace Anvil
{
	public sealed partial class MainWindow
	{
		private readonly NativeInspectOverlay _nativeInspectOverlay = new();
		private bool _nativeInspecting;

		// Where the pointer last was on the map, and in which pane (null = off the map). Kept as a PLACE, so a camera move
		// puts the marks back on it.
		private (GeoPoint Location, int Pane)? _nativeInspectAt;

		// What each pane last sent to its ramp's notch, so only changes go.
		private readonly double?[] _nativeInspectSent = new double?[PaneLayoutInfo.MaxPanes];

		private void InitNativeInspect()
		{
			NativeMapHost.Inspect = _nativeInspectOverlay;
			_nativeInspecting = ViewModel.Radar.IsInspecting;
			ViewModel.Radar.PropertyChanged += OnNativeInspectRadarChanged;
		}

		private void OnNativeInspectRadarChanged(object? sender, PropertyChangedEventArgs e)
		{
			if (e.PropertyName == nameof(RadarViewModel.IsInspecting))
			{
				_nativeInspecting = ViewModel.Radar.IsInspecting;
				if (NativeMapHost.View is { } view) view.ShowsCrosshairCursor = _nativeInspecting;
				if (_nativeInspecting)
				{
					// Frames drawn before Inspect came on are decoded again for their values.
					PumpNativeRadarDecodes();
				}
				else
				{
					// The grids cost two bytes a gate: they go as soon as Inspect is off.
					_nativeRadarValues.Clear();
				}
				RefreshNativeInspect();
			}
			else if (e.PropertyName == nameof(RadarViewModel.PaneLayout))
			{
				RefreshNativeInspect();
			}
		}

		private void StartNativeInspect(NativeMapView view)
		{
			view.MapPointerMoved += OnNativeInspectPointerMoved;
			view.MapPointerExited += OnNativeInspectPointerExited;
			view.CameraChanged += OnNativeInspectCameraChanged;
			view.ShowsCrosshairCursor = _nativeInspecting;
		}

		private void StopNativeInspect(NativeMapView view)
		{
			view.MapPointerMoved -= OnNativeInspectPointerMoved;
			view.MapPointerExited -= OnNativeInspectPointerExited;
			view.CameraChanged -= OnNativeInspectCameraChanged;
			view.ShowsCrosshairCursor = false;
			_nativeInspectAt = null;
			RefreshNativeInspect();
		}

		private void OnNativeInspectPointerMoved(object? sender, MapPointerEventArgs e)
		{
			_nativeInspectAt = (e.Location, e.Pane);
			if (_nativeInspecting) RefreshNativeInspect();
		}

		private void OnNativeInspectPointerExited(object? sender, EventArgs e)
		{
			_nativeInspectAt = null;
			RefreshNativeInspect();
		}

		// The place stays under the marks as the map moves (a wheel zoom under a still pointer reads the same place).
		private void OnNativeInspectCameraChanged(object? sender, EventArgs e)
		{
			if (_nativeInspecting && _nativeInspectAt is not null) RefreshNativeInspect();
		}

		/// <summary>
		/// Reads every visible pane at the pointer's place and fills its mark; hides them all when Inspect is off or the
		/// pointer is off the map. Called on pointer moves, camera moves, and whenever the shown frame, the panes' products
		/// or a decode of the shown frame changes what is under the pointer.
		/// </summary>
		private void RefreshNativeInspect()
		{
			var view = NativeMapHost.View;
			if (!_nativeInspecting || _nativeInspectAt is not { } at || view is null)
			{
				_nativeInspectOverlay.HideAll();
				for (var pane = 0; pane < PaneLayoutInfo.MaxPanes; pane++) SendNativeInspectValue(pane, null);
				return;
			}
			var paneCount = ViewModel.Radar.PaneLayout.PaneCount();
			for (var pane = 0; pane < PaneLayoutInfo.MaxPanes; pane++)
			{
				var mark = _nativeInspectOverlay.Marks[pane];
				var bounds = view.GetPaneBounds(pane);
				if (pane >= paneCount || !view.TryLocationToPoint(at.Location, pane, out var point) || !bounds.Contains(point.X, point.Y))
				{
					mark.Hide();
					SendNativeInspectValue(pane, null);
					continue;
				}
				var reading = ReadNativeInspect(pane, at.Location);
				mark.Show(point, new Rect(bounds.X, bounds.Y, bounds.Width, bounds.Height), pane == at.Pane,
					reading?.Tag ?? "", reading?.Main, reading?.Raw, reading?.Swatch);
				SendNativeInspectValue(pane, reading?.Value);
			}
		}

		// One pane's reading at a place: its product's value on the shown frame, written for the box; null where the pane
		// reads nothing (a model-compare pane, no frame or values yet, or no data there).
		private (double Value, string Tag, string Main, string? Raw, string? Swatch)? ReadNativeInspect(int pane, GeoPoint at)
		{
			if (_nativeModelFieldMirror?.Panes is { } modelPanes && modelPanes.Contains(pane)) return null;
			if (_nativeRadarMirror is not { ShownUrl: { } url } radar) return null;
			var productId = pane < radar.PaneProducts.Count ? radar.PaneProducts[pane] : RadarProducts.Reflectivity.Id;
			// An SRV pane showing velocity (no SRV on this frame yet) reads what it shows.
			if (productId == RadarProducts.StormRelativeVelocity.Id && _nativeRadarShown.GetValueOrDefault(productId) is null)
				productId = RadarProducts.Velocity.Id;
			if (RadarInspect.Spec(productId) is not { } spec) return null;
			if (!_nativeRadarValues.TryGetValue(url, out var grids) || grids.GetValueOrDefault(productId) is not { } grid) return null;
			if (grid.ValueAt(at.Longitude, at.Latitude) is not { } value) return null;

			var unit = _nativeRadarRamps?.Value?.Ramps.GetValueOrDefault(productId)?.Unit ?? "";
			var main = RadarInspect.Main(productId, value, unit, UnitFormat.Current);
			var raw = productId == RadarProducts.Velocity.Id ? RadarInspect.Fold(value, grid.Nyquist) : null;
			return (value, spec.Tag, main, raw, NativeInspectSwatch(url, productId, grid, at));
		}

		// The colour the shown image draws at the place ("#RRGGBB"), or null where it draws nothing (a value under the
		// ramp's floor still reads, as on the page, but has no colour to show). The image and the values share one grid.
		private string? NativeInspectSwatch(string url, string productId, RadarInspectGrid grid, GeoPoint at)
		{
			if (!_nativeRadarFrames.TryGetValue(url, out var images) || images.GetValueOrDefault(productId) is not { } image) return null;
			if (image.Width != grid.Grid.Gates || grid.Grid.CellAt(at.Longitude, at.Latitude) is not { } cell) return null;
			var index = cell.Row * image.Width + cell.Gate;
			if (index >= image.Codes.Length) return null;
			var colour = image.Palette[image.Codes.Span[index]];
			if (colour.A <= 0) return null;
			static int Byte(float c) => (int)Math.Round(Math.Clamp(c, 0, 1) * 255);
			return string.Create(CultureInfo.InvariantCulture, $"#{Byte(colour.R):X2}{Byte(colour.G):X2}{Byte(colour.B):X2}");
		}

		private void SendNativeInspectValue(int pane, double? value)
		{
			if (_nativeInspectSent[pane] == value) return;
			_nativeInspectSent[pane] = value;
			ViewModel.Radar.SetInspectValue(pane, value);
		}
	}
}
