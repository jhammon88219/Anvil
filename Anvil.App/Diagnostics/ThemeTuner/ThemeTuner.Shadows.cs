using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace Anvil.Diagnostics
{
	// THEME TUNER, SHADOWS (the user's ask, 2026-12-14): the shade a temporal pane's activity expander casts up over
	// the layer list, tuned live by three numbers instead of edit-build-run.
	//
	// - STRENGTH: the shade's Opacity. Themed in XAML (Styles.xaml ActivityShadowOpacity), so it is saved PER THEME.
	// - DEPTH: how far up it reaches, in px. The Border's Height AND its negative top Margin, always moved together
	//   (TemporalPaneActivityExpander's rule: it hangs above the band on a margin equal to its height).
	// - FALLOFF: where the fade reaches near-solid (the third gradient stop; the second sits halfway to it). Lower =
	//   a harder edge close to the band, higher = a longer, softer fade. Applies to the ActivityShadowFadeUp brush
	//   instance in place (brush mutation, like the colour rows), so every pane follows at once.
	//
	// Depth and falloff are the same in every theme. The tuner finds the shade by its x:Name
	// (TemporalPaneActivityExpanderShadow) in every open window at each scan, so a pane opened later picks the values up
	// at the next scan, which a panel window opening triggers anyway.
	//
	// SAVING: ThemeTunerShadows.json in LocalState, next to the brush overrides, re-applied at launch (Debug only).
	// Copy changes adds the XAML values to the clipboard text; nothing here writes source files.
	public sealed partial class ThemeTuner
	{
		private const string ActivityShadowName = "TemporalPaneActivityExpanderShadow";
		private const string ActivityShadowBrushKey = "ActivityShadowFadeUp";
		private const string ActivityShadowOpacityKey = "ActivityShadowOpacity";
		private const string AllThemesKey = "All";
		private const string StrengthKey = "Strength";
		private const string DepthKey = "Depth";
		private const string FalloffKey = "Falloff";

		// Saved shadow edits: theme key ("Dark" / "Light" for strength, "All" for depth and falloff) -> name -> value.
		private Dictionary<string, Dictionary<string, double>> _shadowEdits = new();
		private string ShadowsPath => System.IO.Path.Combine(Windows.Storage.ApplicationData.Current.LocalFolder.Path, "ThemeTunerShadows.json");

		// The XAML values, read the first time a scan sees the shade and its brush (before any edit is applied).
		private double? _shadowDepthOriginal;
		private double? _shadowFalloffOriginal;
		private readonly List<FrameworkElement> _shadowElements = new();

		// ===== What the window binds to =================================================================

		private bool _isShadowsExpanded = true;

		/// <summary>The Shadows card is open.</summary>
		public bool IsShadowsExpanded
		{
			get => _isShadowsExpanded;
			set => SetProperty(ref _isShadowsExpanded, value);
		}

		/// <summary>The activity shadow's opacity in the drawn theme, 0 to 1.</summary>
		public double ActivityShadowStrength
		{
			get => ShadowValue(ThemeKey, StrengthKey) ?? ShadowStrengthOriginal;
			set => SetShadowValue(ThemeKey, StrengthKey, Math.Round(value, 2), ShadowStrengthOriginal);
		}

		/// <summary>How far up the activity shadow reaches, in px (all themes).</summary>
		public double ActivityShadowDepth
		{
			get => ShadowValue(AllThemesKey, DepthKey) ?? ShadowDepthOriginal;
			set => SetShadowValue(AllThemesKey, DepthKey, Math.Round(value), ShadowDepthOriginal);
		}

		/// <summary>Where the activity shadow's fade turns near-solid, 0.1 to 1 of its depth (all themes).</summary>
		public double ActivityShadowFalloff
		{
			get => ShadowValue(AllThemesKey, FalloffKey) ?? ShadowFalloffOriginal;
			set => SetShadowValue(AllThemesKey, FalloffKey, Math.Round(value, 2), ShadowFalloffOriginal);
		}

		/// <summary>"Found on 2 panes", or why nothing changes yet.</summary>
		public string ShadowScanText
		{
			get => _shadowScanText;
			private set => SetProperty(ref _shadowScanText, value);
		}
		private string _shadowScanText = "Not scanned yet";

		/// <summary>The original values, for the card's "XAML" line.</summary>
		public string ShadowOriginalText =>
			$"XAML: strength {ShadowStrengthOriginal:0.##}, depth {ShadowDepthOriginal:0} px, falloff {ShadowFalloffOriginal:0.##}";

		/// <summary>Any shadow value differs from its XAML value (any theme).</summary>
		public bool HasShadowEdits => ShadowEditCount > 0;

		private int ShadowEditCount => _shadowEdits.Values.Sum(map => map.Count);

		// ===== Originals ==================================================================================

		private double ShadowStrengthOriginal => ReadThemeDouble(ActivityShadowOpacityKey) ?? 1;

		private double ShadowDepthOriginal => _shadowDepthOriginal ?? 36;

		private double ShadowFalloffOriginal => _shadowFalloffOriginal ?? 0.5;

		// A themed x:Double straight out of Styles.xaml's dictionary for the DRAWN theme (never through
		// Application.Resources.TryGetValue, which answers for the app's theme; see the header in ThemeTuner.cs).
		private double? ReadThemeDouble(string key)
		{
			foreach (var merged in Application.Current.Resources.MergedDictionaries)
			{
				foreach (var themeKey in DictionaryKeysFor(ThemeKey))
				{
					if (merged.ThemeDictionaries.TryGetValue(themeKey, out var value) && value is ResourceDictionary theme
						&& theme.TryGetValue(key, out var found) && found is double d)
					{
						return d;
					}
				}
			}
			return null;
		}

		private static LinearGradientBrush? ActivityShadowBrush =>
			Application.Current.Resources.TryGetValue(ActivityShadowBrushKey, out var value) ? value as LinearGradientBrush : null;

		// ===== Edit, apply, reset =========================================================================

		private double? ShadowValue(string theme, string name) =>
			_shadowEdits.TryGetValue(theme, out var map) && map.TryGetValue(name, out var v) ? v : null;

		private void SetShadowValue(string theme, string name, double value, double original)
		{
			if (!_shadowEdits.TryGetValue(theme, out var map)) _shadowEdits[theme] = map = new();
			if (Math.Abs(value - original) < 0.001) map.Remove(name);
			else map[name] = value;
			ApplyShadows();
			RaiseShadowProperties();
			UpdateFooter();
			_saveTimer.Stop();
			_saveTimer.Start();
		}

		/// <summary>Puts every shadow value back to its XAML value, in every theme.</summary>
		public void ResetShadows()
		{
			_shadowEdits.Clear();
			ApplyShadows();
			RaiseShadowProperties();
			UpdateFooter();
			_saveTimer.Stop();
			_saveTimer.Start();
		}

		private void RaiseShadowProperties()
		{
			OnPropertyChanged(nameof(ActivityShadowStrength));
			OnPropertyChanged(nameof(ActivityShadowDepth));
			OnPropertyChanged(nameof(ActivityShadowFalloff));
			OnPropertyChanged(nameof(ShadowOriginalText));
			OnPropertyChanged(nameof(HasShadowEdits));
		}

		/// <summary>Finds the shade in every open window (Rescan calls this), reads its originals once, and applies the
		/// current values: an edited one, or the XAML one (so a reset, or a theme change, lands too).</summary>
		private void ScanShadows()
		{
			_shadowElements.Clear();
			foreach (var root in Roots()) FindNamed(root, ActivityShadowName, _shadowElements);

			if (_shadowDepthOriginal is null && _shadowElements.FirstOrDefault() is { } first) _shadowDepthOriginal = first.Height;
			if (_shadowFalloffOriginal is null && ActivityShadowBrush is { GradientStops.Count: 4 } brush) _shadowFalloffOriginal = brush.GradientStops[2].Offset;

			ApplyShadows();
			int count = _shadowElements.Count;
			ShadowScanText = count == 0 ? "No activity shadow on screen: open a temporal pane, then Rescan"
				: $"Found on {count} pane{(count == 1 ? "" : "s")}, scanned {DateTime.Now:h:mm:ss}";
			RaiseShadowProperties();
		}

		private void ApplyShadows()
		{
			// Important: only once the originals are known, so the first sighting is always the XAML value.
			if (_shadowDepthOriginal is null) return;
			double strength = ActivityShadowStrength, depth = ActivityShadowDepth, falloff = ActivityShadowFalloff;
			foreach (var element in _shadowElements)
			{
				element.Opacity = strength;
				element.Height = depth;
				var m = element.Margin;
				element.Margin = new Thickness(m.Left, -depth, m.Right, m.Bottom);
			}
			if (ActivityShadowBrush is { GradientStops.Count: 4 } brush)
			{
				brush.GradientStops[1].Offset = falloff / 2;
				brush.GradientStops[2].Offset = falloff;
			}
		}

		private static void FindNamed(DependencyObject node, string name, List<FrameworkElement> found)
		{
			if (node is FrameworkElement { Name: var n } element && n == name) found.Add(element);
			int count = VisualTreeHelper.GetChildrenCount(node);
			for (int i = 0; i < count; i++) FindNamed(VisualTreeHelper.GetChild(node, i), name, found);
		}

		// ===== Saving and copying =========================================================================

		private void LoadShadows()
		{
			try
			{
				if (File.Exists(ShadowsPath))
				{
					_shadowEdits = JsonSerializer.Deserialize<Dictionary<string, Dictionary<string, double>>>(File.ReadAllText(ShadowsPath)) ?? new();
				}
			}
			catch (Exception ex)
			{
				_logger.LogWarning(ex, "ThemeTuner: could not read {Path}; starting with no shadow edits", ShadowsPath);
				_shadowEdits = new();
			}
		}

		private void SaveShadows()
		{
			try
			{
				File.WriteAllText(ShadowsPath, JsonSerializer.Serialize(_shadowEdits, new JsonSerializerOptions { WriteIndented = true }));
			}
			catch (Exception ex)
			{
				_logger.LogWarning(ex, "ThemeTuner: could not save {Path}", ShadowsPath);
			}
		}

		// The shadow part of Copy changes: each edited value as the XAML that holds it, with the old value beside it.
		private void AppendShadowChanges(StringBuilder text)
		{
			if (!HasShadowEdits) return;
			text.AppendLine("<!-- Theme Tuner shadow edits: the temporal panes' activity shadow -->");
			foreach (var theme in new[] { "Dark", "Light" })
			{
				if (ShadowValue(theme, StrengthKey) is double strength)
				{
					var dictKey = theme == "Light" ? "Light" : "Default";
					text.AppendLine($"<!-- Controls/Styles.xaml, ThemeDictionaries x:Key=\"{dictKey}\" -->");
					text.AppendLine($"<x:Double x:Key=\"{ActivityShadowOpacityKey}\">{strength:0.##}</x:Double>");
				}
			}
			if (ShadowValue(AllThemesKey, DepthKey) is double depth)
			{
				text.AppendLine($"<!-- TemporalPanes/TemporalPaneActivityExpander.xaml, {ActivityShadowName} (was {ShadowDepthOriginal:0}) -->");
				text.AppendLine($"Height=\"{depth:0}\" Margin=\"0,-{depth:0},0,0\"");
			}
			if (ShadowValue(AllThemesKey, FalloffKey) is double falloff)
			{
				text.AppendLine($"<!-- Controls/Styles.xaml, {ActivityShadowBrushKey}: the two middle stops (was {ShadowFalloffOriginal / 2:0.###} and {ShadowFalloffOriginal:0.###}) -->");
				text.AppendLine($"<GradientStop Color=\"#8C000000\" Offset=\"{falloff / 2:0.###}\"/>");
				text.AppendLine($"<GradientStop Color=\"#E6000000\" Offset=\"{falloff:0.###}\"/>");
			}
			text.AppendLine();
		}
	}
}
