using System.Collections.Generic;
using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.UI.Xaml.Media;
using Windows.UI;

namespace Anvil.Diagnostics
{
	/// <summary>
	/// One row of the Debug-only Theme Tuner: one named brush (Source + Key) in the theme Anvil is drawing, with the
	/// live <see cref="SolidColorBrush"/> instances that carry it and how many on-screen elements draw with them.
	/// </summary>
	/// <remarks>
	/// Important: Instances, not one brush. A key declared in a UserControl's own ThemeDictionaries exists once PER
	/// INSTANCE of that control, so an edit is written to every copy the last scan found.
	/// Important: only a row with a PART (ThemeTunerCatalogue names it) is ever listed or edited. The scan makes rows for
	/// every other brush too (WinUI's own, and colours fixed in the XAML), so a pick can say what it landed on.
	/// </remarks>
	public sealed partial class ThemeTunerBrush : ObservableObject
	{
		public ThemeTunerBrush(string source, string key, Color original)
		{
			Source = source;
			Key = key;
			if (ThemeTunerCatalogue.Find(Id) is { } named)
			{
				IsNamed = true;
				IsThemeless = named.Part.Themeless;
				Part = named.Part.Name;
				Paints = named.Part.Paints;
				Place = named.Place.Title;
			}
			OriginalColor = original;
			_nowColor = original;
			Preview = new SolidColorBrush(original);         // the row's own swatch brush (data colour, not the theme's)
			OriginalPreview = new SolidColorBrush(original);
		}

		/// <summary>Where the brush is declared: "App" (Controls/Styles.xaml), "WinUI" (XamlControlsResources), a
		/// control type that declares it in its own ThemeDictionaries, or "Unnamed".</summary>
		public string Source { get; }

		public string Key { get; }

		/// <summary>The saved-overrides id: Source|Key.</summary>
		public string Id => Source + "|" + Key;

		/// <summary>Anvil has a name for it, so it is listed and can be tuned.</summary>
		public bool IsNamed { get; }

		/// <summary>One brush for every theme, so a theme change has to put its colour back (Rescan does).</summary>
		internal bool IsThemeless { get; }

		/// <summary>Anvil's name for it ("Page"), or empty.</summary>
		public string Part { get; } = "";

		/// <summary>The side-list place it belongs to ("Settings window"), or empty.</summary>
		public string Place { get; } = "";

		/// <summary>What it paints, by Anvil control name, or empty.</summary>
		public string Paints { get; } = "";

		/// <summary>The line under the name: the brush's key, or "Shared" for the few Anvil borrows from WinUI (the tuner
		/// shows no WinUI names).</summary>
		public string KeyText => Source == ThemeTunerCatalogue.WinUi ? "Shared across Anvil" : Key;

		/// <summary>The XAML value, read the first time the tuner saw the brush, before any edit.</summary>
		public Color OriginalColor { get; }

		public SolidColorBrush OriginalPreview { get; }

		/// <summary>The swatch: follows <see cref="NowColor"/>.</summary>
		public SolidColorBrush Preview { get; }

		/// <summary>The live brush instances found by the last scan (written by every edit).</summary>
		internal List<SolidColorBrush> Instances { get; } = new();

		private Color _nowColor;

		/// <summary>The colour the brush has now (an edit, or the original).</summary>
		public Color NowColor
		{
			get => _nowColor;
			set
			{
				if (!SetProperty(ref _nowColor, value)) return;
				Preview.Color = value;
				OnPropertyChanged(nameof(Hex));
				OnPropertyChanged(nameof(IsEdited));
			}
		}

		public string Hex => ToHex(NowColor);

		public string OriginalHex => ToHex(OriginalColor);

		public bool IsEdited => IsNamed && NowColor != OriginalColor;

		private int _onScreen;

		/// <summary>On-screen elements drawing with this brush at the last scan.</summary>
		public int OnScreen
		{
			get => _onScreen;
			set
			{
				if (SetProperty(ref _onScreen, value)) OnPropertyChanged(nameof(IsOnScreen));
			}
		}

		public bool IsOnScreen => OnScreen > 0;

		private bool _isSelected;

		public bool IsSelected
		{
			get => _isSelected;
			set => SetProperty(ref _isSelected, value);
		}

		public static string ToHex(Color c) => $"#{c.A:X2}{c.R:X2}{c.G:X2}{c.B:X2}";
	}
}
