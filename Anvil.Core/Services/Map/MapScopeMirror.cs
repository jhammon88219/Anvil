using System;
using System.Text.Json;
using Anvil.Models;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Anvil.Services
{
	/// <summary>
	/// NATIVE-MAP (bolt-on): what the map PAGE knows about the radar's range rings and range ruler (radar-scope.js,
	/// radar-ruler.js), kept in C# so the native map draws the same (MainWindow.NativeMapScope.cs).
	/// </summary>
	/// <remarks>
	/// <para>
	/// The SETTINGS come from <see cref="MapService"/>'s calls that send them to the page (setRangeRings,
	/// setRangeRingStyle, setScopeColor, setDistanceUnits, setRangeRuler, setRangeRulerAnchor). The SITE and the REACH
	/// (how far the displayed frame's reflectivity and velocity go) are only known to radar.js, which is sealed: the
	/// page's radar-scope.js (not sealed) posts them as it draws the rings (<c>scopeReach</c>), and
	/// <see cref="SetReach"/> takes them. Zero reach = no rings and no ruler (no frame shown, a new site, a clear).
	/// </para>
	/// <para>The style is parsed and clamped the way radar-scope.js setStyle does, so a malformed value never draws.</para>
	/// </remarks>
	public sealed class MapScopeMirror : ObservableObject
	{
		/// <summary>Runs a change on the UI thread; null runs it at once (tests).</summary>
		public Action<Action>? Post { get; set; }

		/// <summary>Which rings (radar-scope.js setRings). Spacing 0 = Auto.</summary>
		public sealed record RingChoice(bool All, bool Refl, bool Vel, bool Dist, int Spacing, bool Site);

		/// <summary>One ring's look: colour ("" = the theme's), opacity, width, pattern (solid / dashed / dotted / dashdot).</summary>
		public sealed record RingLook(string Color, double Opacity, double Width, string Line);

		/// <summary>The distance labels' look.</summary>
		public sealed record LabelLook(string Color, double Opacity, double Size, double Halo, string HaloColor, string Font,
			string Placement, bool Units, int Axes);

		/// <summary>The rings' whole look (radar-scope.js `style`).</summary>
		public sealed record ScopeLook(RingLook Refl, RingLook Vel, RingLook Dist, LabelLook Label, int Bearing, bool Handle, double Knob);

		/// <summary>The ruler's origin: the site, or your location when asked for and there is one.</summary>
		public sealed record RulerAnchor(bool Wanted, bool Has, double Longitude, double Latitude);

		/// <summary>The displayed frame: where the radar is, and how far its reflectivity and velocity reach (metres).</summary>
		public sealed record Reach(double SiteLatitude, double SiteLongitude, double Reflectivity, double Velocity);

		public static readonly ScopeLook DefaultLook = new(
			new RingLook("", 0.55, 1.3, "solid"),
			new RingLook("", 0.6, 1.2, "dashed"),
			new RingLook("", 0.45, 0.8, "dotted"),
			new LabelLook("", 1, 10, 1.2, "", "medium", "above", true, 1),
			0, true, 32);

		private RingChoice _rings = new(true, true, true, false, 0, true);
		private ScopeLook _look = DefaultLook;
		private string _scopeColor = "";
		private string _units = DistanceUnits.Kilometers;
		private bool _rulerOn;
		private RulerAnchor _anchor = new(false, false, 0, 0);
		private Reach _reach = new(0, 0, 0, 0);

		public RingChoice Rings { get => _rings; private set => SetProperty(ref _rings, value); }
		public ScopeLook Look { get => _look; private set => SetProperty(ref _look, value); }

		/// <summary>The user's colour for the outline ring and the ruler ink ("#RRGGBB"), or "" for the theme's.</summary>
		public string ScopeColor { get => _scopeColor; private set => SetProperty(ref _scopeColor, value); }

		/// <summary>The distance unit token (km / mi / nm) the distance rings and the ruler speak.</summary>
		public string Units { get => _units; private set => SetProperty(ref _units, value); }

		public bool RulerOn { get => _rulerOn; private set => SetProperty(ref _rulerOn, value); }
		public RulerAnchor Anchor { get => _anchor; private set => SetProperty(ref _anchor, value); }
		public Reach DisplayedReach { get => _reach; private set => SetProperty(ref _reach, value); }

		public void SetRings(bool all, bool refl, bool vel, bool dist, int spacing, bool site) =>
			Run(() => Rings = new RingChoice(all, refl, vel, dist, Math.Max(0, spacing), site));

		public void SetStyle(string styleJson) => Run(() =>
		{
			try
			{
				using var document = JsonDocument.Parse(styleJson);
				Look = Merge(Look, document.RootElement);
			}
			catch (JsonException)
			{
				// Malformed: keep the current look, as radar-scope.js does.
			}
		});

		public void SetScopeColor(string hex) => Run(() => ScopeColor = Hex(hex));

		public void SetUnits(string unit) => Run(() => Units = DistanceUnits.Normalize(unit));

		public void SetRuler(bool on) => Run(() => RulerOn = on);

		public void SetRulerAnchor(bool wanted, bool has, double longitude, double latitude) =>
			Run(() => Anchor = new RulerAnchor(wanted, has && double.IsFinite(longitude) && double.IsFinite(latitude), longitude, latitude));

		/// <summary>The page drew the rings for a frame (radar-scope.js), or dropped them (zero reach).</summary>
		public void SetReach(double reflectivity, double velocity, double siteLatitude, double siteLongitude) =>
			Run(() => DisplayedReach = reflectivity > 0 && double.IsFinite(siteLatitude) && double.IsFinite(siteLongitude)
				? new Reach(siteLatitude, siteLongitude, reflectivity, velocity > 0 ? velocity : 0)
				: new Reach(0, 0, 0, 0));

		/// <summary>The native label handle was dragged: the labels move at once (the setting is saved by the view model).</summary>
		public void SetLabelBearing(int degrees) => Run(() => Look = Look with { Bearing = ((degrees % 360) + 360) % 360 });

		// radar-scope.js setStyle: each field clamped, anything missing or malformed keeps its current value.
		private static ScopeLook Merge(ScopeLook current, JsonElement o)
		{
			RingLook Ring(RingLook ring, string name)
			{
				if (!o.TryGetProperty(name, out var r) || r.ValueKind != JsonValueKind.Object) return ring;
				return new RingLook(Hex(Str(r, "color")), Num(r, "op", 0.05, 1, ring.Opacity), Num(r, "w", 0.5, 6, ring.Width),
					Str(r, "line") is "solid" or "dashed" or "dotted" or "dashdot" ? Str(r, "line")! : ring.Line);
			}
			var label = current.Label;
			if (o.TryGetProperty("label", out var l) && l.ValueKind == JsonValueKind.Object)
			{
				var axes = (int)Num(l, "axes", 0, 8, label.Axes);
				label = new LabelLook(Hex(Str(l, "color")), Num(l, "op", 0.05, 1, label.Opacity), Num(l, "size", 8, 24, label.Size),
					Num(l, "halo", 0, 4, label.Halo), Hex(Str(l, "haloColor")),
					Str(l, "font") is "regular" or "medium" or "italic" ? Str(l, "font")! : label.Font,
					Str(l, "placement") is "above" or "on" or "below" ? Str(l, "placement")! : label.Placement,
					l.TryGetProperty("units", out var u) && u.ValueKind is JsonValueKind.True or JsonValueKind.False ? u.GetBoolean() : label.Units,
					axes is 1 or 2 or 4 ? axes : label.Axes);
			}
			var bearing = (int)Math.Round(Num(o, "bearing", -1e6, 1e6, current.Bearing));
			return new ScopeLook(Ring(current.Refl, "refl"), Ring(current.Vel, "vel"), Ring(current.Dist, "dist"), label,
				((bearing % 360) + 360) % 360,
				o.TryGetProperty("handle", out var h) && h.ValueKind is JsonValueKind.True or JsonValueKind.False ? h.GetBoolean() : current.Handle,
				Num(o, "knob", 20, 48, current.Knob));
		}

		private static string? Str(JsonElement e, string name) =>
			e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

		private static double Num(JsonElement e, string name, double low, double high, double fallback) =>
			e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetDouble(out var d) && double.IsFinite(d)
				? Math.Clamp(d, low, high) : fallback;

		private static string Hex(string? value) =>
			value is { Length: 7 } && value[0] == '#' && value.AsSpan(1).IndexOfAnyExcept("0123456789abcdefABCDEF") < 0 ? value : "";

		private void Run(Action change)
		{
			if (Post is { } post) post(change);
			else change();
		}
	}
}
