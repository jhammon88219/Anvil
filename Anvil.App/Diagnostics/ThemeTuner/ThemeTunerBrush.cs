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
	/// Important: an UNNAMED row is a brush on screen that no theme dictionary owns (a hard-coded colour in XAML). It is
	/// listed so it can be found, never tuned: its fix is in the XAML.
	/// </remarks>
	public sealed partial class ThemeTunerBrush : ObservableObject
	{
		public ThemeTunerBrush(string source, string key, bool isWinUi, bool isTunable, Color original)
		{
			Source = source;
			Key = key;
			IsWinUi = isWinUi;
			IsTunable = isTunable;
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

		public bool IsWinUi { get; }

		/// <summary>False for unnamed colours (nothing to save an edit against).</summary>
		public bool IsTunable { get; }

		/// <summary>The control family (Everything mode) or token group this row is listed under.</summary>
		public string Group { get; set; } = "";

		/// <summary>The XAML value, read the first time the tuner saw the brush, before any edit.</summary>
		public Color OriginalColor { get; }

		public SolidColorBrush OriginalPreview { get; }

		/// <summary>The swatch: follows <see cref="NowColor"/>.</summary>
		public SolidColorBrush Preview { get; }

		/// <summary>The live brush instances found by the last scan (written by every edit).</summary>
		internal List<SolidColorBrush> Instances { get; } = new();

		/// <summary>Up to three on-screen elements drawing with it, for the editor's "Used by" line.</summary>
		internal List<string> UsedBySamples { get; } = new();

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

		public bool IsEdited => IsTunable && NowColor != OriginalColor;

		private int _onScreen;

		/// <summary>On-screen elements drawing with this brush at the last scan.</summary>
		public int OnScreen
		{
			get => _onScreen;
			set
			{
				if (!SetProperty(ref _onScreen, value)) return;
				OnPropertyChanged(nameof(CountText));
				OnPropertyChanged(nameof(IsOnScreen));
			}
		}

		public bool IsOnScreen => OnScreen > 0;

		public string CountText => OnScreen > 0 ? OnScreen.ToString() : "none";

		private string _aliasOf = "";

		/// <summary>The key this one shares its brush instance with (a StaticResource alias), or empty.</summary>
		public string AliasOf
		{
			get => _aliasOf;
			set => SetProperty(ref _aliasOf, value);
		}

		private string _usedByText = "";

		public string UsedByText
		{
			get => _usedByText;
			set => SetProperty(ref _usedByText, value);
		}

		private bool _isSelected;

		public bool IsSelected
		{
			get => _isSelected;
			set => SetProperty(ref _isSelected, value);
		}

		public static string ToHex(Color c) => $"#{c.A:X2}{c.R:X2}{c.G:X2}{c.B:X2}";
	}
}
