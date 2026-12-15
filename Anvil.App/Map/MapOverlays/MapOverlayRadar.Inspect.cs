// ===== RADAR INSPECT (cutover phase 4, docs/radar-cutover-plan.md), the port of radar-inspect.js =====
//
// While Radar > Inspect is on (RadarViewModel.IsInspecting) the pointer is a crosshair, and every visible pane shows the
// value its radar product has at the pointer's place: a readout box beside it (look B: swatch, product tag, value, and on
// velocity the fold line), and on the panes the pointer is not in a mirrored cross. The value comes from engine V2's
// value grids (RadarInspectGrid, built by MapOverlayRadar.cs while Inspect is on), so it is the painted gate's. Each
// pane's value also goes to its ramp's notch (RadarViewModel.SetInspectValue), as the page posts it. Model-compare panes
// read nothing (radar-inspect.js skips them).
//
// BACK OUT = delete this file, NativeInspectOverlay.cs, NativeMapHost's Inspect layer and DP, RadarInspect.cs, and the
// Inspect lines in MapOverlayRadar.cs.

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

namespace Anvil.Map.MapOverlays
{
	public sealed partial class MapOverlayRadar
	{
		private readonly NativeInspectOverlay _inspectOverlay = new();
		private bool _inspecting;

		// Where the pointer last was on the map, and in which pane (null = off the map). Kept as a PLACE, so a camera move
		// puts the marks back on it.
		private (GeoPoint Location, int Pane)? _inspectAt;

		// What each pane last sent to its ramp's notch, so only changes go.
		private readonly double?[] _inspectSent = new double?[PaneLayoutInfo.MaxPanes];

		// From the constructor.
		private void InitInspect()
		{
			_host.Inspect = _inspectOverlay;
			_inspecting = _viewModel.Radar.IsInspecting;
			_viewModel.Radar.PropertyChanged += OnInspectRadarChanged;
		}

		private void OnInspectRadarChanged(object? sender, PropertyChangedEventArgs e)
		{
			if (e.PropertyName == nameof(RadarViewModel.IsInspecting))
			{
				_inspecting = _viewModel.Radar.IsInspecting;
				if (_host.View is { } view) view.ShowsCrosshairCursor = _inspecting;
				if (_inspecting)
				{
					// Frames drawn before Inspect came on are decoded again for their values.
					PumpDecodes();
				}
				else
				{
					// The grids cost two bytes a gate: they go as soon as Inspect is off.
					_values.Clear();
				}
				RefreshInspect();
			}
			else if (e.PropertyName == nameof(RadarViewModel.PaneLayout))
			{
				RefreshInspect();
			}
		}

		private void StartInspect(NativeMapView view)
		{
			view.MapPointerMoved += OnInspectPointerMoved;
			view.MapPointerExited += OnInspectPointerExited;
			view.CameraChanged += OnInspectCameraChanged;
			view.ShowsCrosshairCursor = _inspecting;
		}

		private void StopInspect(NativeMapView view)
		{
			view.MapPointerMoved -= OnInspectPointerMoved;
			view.MapPointerExited -= OnInspectPointerExited;
			view.CameraChanged -= OnInspectCameraChanged;
			view.ShowsCrosshairCursor = false;
			_inspectAt = null;
			RefreshInspect();
		}

		private void OnInspectPointerMoved(object? sender, MapPointerEventArgs e)
		{
			_inspectAt = (e.Location, e.Pane);
			if (_inspecting) RefreshInspect();
		}

		private void OnInspectPointerExited(object? sender, EventArgs e)
		{
			_inspectAt = null;
			RefreshInspect();
		}

		// The place stays under the marks as the map moves (a wheel zoom under a still pointer reads the same place).
		private void OnInspectCameraChanged(object? sender, EventArgs e)
		{
			if (_inspecting && _inspectAt is not null) RefreshInspect();
		}

		/// <summary>
		/// Reads every visible pane at the pointer's place and fills its mark; hides them all when Inspect is off or the
		/// pointer is off the map. Called on pointer moves, camera moves, and whenever the shown frame, the panes' products
		/// or a decode of the shown frame changes what is under the pointer.
		/// </summary>
		private void RefreshInspect()
		{
			var view = _host.View;
			if (!_inspecting || _inspectAt is not { } at || view is null)
			{
				_inspectOverlay.HideAll();
				for (var pane = 0; pane < PaneLayoutInfo.MaxPanes; pane++) SendInspectValue(pane, null);
				return;
			}
			var paneCount = _viewModel.Radar.PaneLayout.PaneCount();
			for (var pane = 0; pane < PaneLayoutInfo.MaxPanes; pane++)
			{
				var mark = _inspectOverlay.Marks[pane];
				var bounds = view.GetPaneBounds(pane);
				if (pane >= paneCount || !view.TryLocationToPoint(at.Location, pane, out var point) || !bounds.Contains(point.X, point.Y))
				{
					mark.Hide();
					SendInspectValue(pane, null);
					continue;
				}
				var reading = ReadInspect(pane, at.Location);
				mark.Show(point, new Rect(bounds.X, bounds.Y, bounds.Width, bounds.Height), pane == at.Pane,
					reading?.Tag ?? "", reading?.Main, reading?.Raw, reading?.Swatch);
				SendInspectValue(pane, reading?.Value);
			}
		}

		// One pane's reading at a place: its product's value on the shown frame, written for the box; null where the pane
		// reads nothing (a model-compare pane, no frame or values yet, or no data there).
		private (double Value, string Tag, string Main, string? Raw, string? Swatch)? ReadInspect(int pane, GeoPoint at)
		{
			if (_modelField.Panes is { } modelPanes && modelPanes.Contains(pane)) return null;
			if (_radar is not { } radar || PaneUrl(pane) is not { Length: > 0 } url) return null;
			var productId = pane < radar.PaneProducts.Count ? radar.PaneProducts[pane] : RadarProducts.Reflectivity.Id;
			// An SRV pane showing velocity (no SRV on this frame yet) reads what it shows.
			if (productId == RadarProducts.StormRelativeVelocity.Id && (radar.PaneTilts[pane] is null
				? _shown.GetValueOrDefault(productId) is null
				: _frames.GetValueOrDefault(url)?.ContainsKey(productId) != true))
				productId = RadarProducts.Velocity.Id;
			if (RadarInspect.Spec(productId) is not { } spec) return null;
			if (!_values.TryGetValue(url, out var grids) || grids.GetValueOrDefault(productId) is not { } grid) return null;
			if (grid.ValueAt(at.Longitude, at.Latitude) is not { } value) return null;

			var unit = _ramps.Value?.Ramps.GetValueOrDefault(productId)?.Unit ?? "";
			var main = RadarInspect.Main(productId, value, unit, UnitFormat.Current);
			var raw = productId == RadarProducts.Velocity.Id ? RadarInspect.Fold(value, grid.Nyquist) : null;
			return (value, spec.Tag, main, raw, InspectSwatch(url, productId, grid, at));
		}

		// The colour the shown image draws at the place ("#RRGGBB"), or null where it draws nothing (a value under the
		// ramp's floor still reads, as on the page, but has no colour to show). The image and the values share one grid.
		private string? InspectSwatch(string url, string productId, RadarInspectGrid grid, GeoPoint at)
		{
			if (!_frames.TryGetValue(url, out var images) || images.GetValueOrDefault(productId) is not { } image) return null;
			if (image.Width != grid.Grid.Gates || grid.Grid.CellAt(at.Longitude, at.Latitude) is not { } cell) return null;
			var index = cell.Row * image.Width + cell.Gate;
			if (index >= image.Codes.Length) return null;
			var colour = image.Palette[image.Codes.Span[index]];
			if (colour.A <= 0) return null;
			static int Byte(float c) => (int)Math.Round(Math.Clamp(c, 0, 1) * 255);
			return string.Create(CultureInfo.InvariantCulture, $"#{Byte(colour.R):X2}{Byte(colour.G):X2}{Byte(colour.B):X2}");
		}

		private void SendInspectValue(int pane, double? value)
		{
			if (_inspectSent[pane] == value) return;
			_inspectSent[pane] = value;
			_viewModel.Radar.SetInspectValue(pane, value);
		}
	}
}
