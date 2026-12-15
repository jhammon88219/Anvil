using Anvil.Models;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Anvil.ViewModels
{
	/// <summary>
	/// One entry in the radar site selector: a display label plus the site it selects.
	/// A null <see cref="Site"/> is the "None" entry, which clears the radar layer.
	/// </summary>
	public record RadarOption(string Label, RadarSite? Site);

	/// <summary>
	/// One entry in the radar Tilt (elevation) selector. <see cref="Angle"/> is the elevation angle in
	/// degrees, or null for the BASE tilt - which is not merely "the lowest angle" but a distinct mode:
	/// it's the only tilt the near-real-time live frame exists at, and the only one whose fetch can use
	/// the cheap range-prefix path, so it keeps a null angle end-to-end (see
	/// <c>ILevel2RadarService.EnsureCachedAsync</c>).
	///
	/// The list comes from the VCP's designed elevation table, read out of the metadata that every
	/// cached tilt carries - so the choices are what the radar ACTUALLY scans in its current VCP, and
	/// they change when the radar switches VCP (clear-air scans fewer tilts than precip).
	/// </summary>
	public record RadarTiltOption(string Label, float? Angle);

	/// <summary>
	/// One entry in the radar Product (moment) selector - the C# mirror of the JS registry in
	/// <c>radar-products.js</c>. <see cref="Id"/> is the product id passed to <c>window.setRadarProduct</c>
	/// (must match the JS ids); <see cref="ShortLabel"/> is what the combo shows ("Ref"/"Vel"/...) with
	/// <see cref="Label"/> as the full name behind a tooltip.
	///
	/// Observable (not a record) because <see cref="Ramp"/> is filled in LATER: the ramps are pushed from
	/// the WebView (radar-ramps.js) once it loads, and the combo draws each product's ramp from it - so the
	/// option has to raise a change when its ramp lands.
	/// </summary>
	public sealed class RadarProductOption : ObservableObject
	{
		public RadarProductOption(string id, string label, string shortLabel, string key)
		{
			Id = id;
			Label = label;
			ShortLabel = shortLabel;
			Key = key;
		}

		/// <summary>Product id - must match the JS product id (radar-products.js).</summary>
		public string Id { get; }

		/// <summary>Full product name (the combo item's tooltip).</summary>
		public string Label { get; }

		/// <summary>Compact name shown in the combo ("Ref", "Vel", "CC", "KDP", "ZDR", "SW").</summary>
		public string ShortLabel { get; }

		/// <summary>The number key that picks it ("1" to "7"), shown in the dropdown: its place in the list
		/// (<see cref="RadarPaneKeysViewModel.PickProduct"/>).</summary>
		public string Key { get; }

		private RadarRampInfo? _ramp;

		/// <summary>This product's color ramp, pushed from the WebView once radar-ramps.js loads (null
		/// until then). The combo renders it as the product's scale bar.</summary>
		public RadarRampInfo? Ramp
		{
			get => _ramp;
			set
			{
				// Reference equality on purpose: the ramp is pushed once from the WebView, and a new
				// RadarRampInfo instance should raise even if value-equal to a prior one.
				if (ReferenceEquals(_ramp, value)) return;
				_ramp = value;
				OnPropertyChanged();
			}
		}
	}
}
