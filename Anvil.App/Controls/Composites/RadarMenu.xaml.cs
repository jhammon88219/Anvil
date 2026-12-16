using System;
using System.ComponentModel;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.UI.ViewManagement;
using Anvil.Models;
using Anvil.ViewModels;

namespace Anvil.Controls.Composites
{
	/// <summary>
	/// The body of the top bar's Radar menu: Pane Mode, a product and tilt line per map pane, the keys that do the same,
	/// then the home site and favorites, the favorites-only tick, Unload and Open Atlas. See the XAML header for the rules.
	/// </summary>
	public sealed partial class RadarMenu : UserControl
	{
		private const double GreyedOpacity = 0.36;

		private RadarSiteFavoritesViewModel? _watched;

		// Kept as a field: UISettings only raises ColorValuesChanged while the instance is alive.
		private readonly UISettings _uiSettings = new();

		public RadarMenu()
		{
			InitializeComponent();
			ActualThemeChanged += (_, _) => ShowTiltLinkAccent();
		}

		/// <summary>The coordinator view model; bound from the host.</summary>
		public MapViewModel ViewModel
		{
			get => (MapViewModel)GetValue(ViewModelProperty);
			set => SetValue(ViewModelProperty, value);
		}

		public static readonly DependencyProperty ViewModelProperty =
			DependencyProperty.Register(nameof(ViewModel), typeof(MapViewModel), typeof(RadarMenu), new PropertyMetadata(null));

		/// <summary>Raised after Unload and Open Atlas - the host closes the flyout. Every other pick leaves it open.</summary>
		public event EventHandler? Acted;

		// -- x:Bind functions --
		// E80F Home / E735 FavoriteStarFill.
		public static string SiteGlyph(bool isHome) => isHome ? "" : "";

		public bool Free(bool locked) => !locked;

		// The Pane Mode line's mark: its first block covers the whole square in Single, the left half in Double.
		public int PaneModeMarkAcross(PaneLayout layout) => layout == PaneLayout.Single ? 2 : 1;

		public int PaneModeMarkDown(PaneLayout layout) => layout == PaneLayout.Quad ? 1 : 2;

		/// <summary>A block that only shows once the layout has this many panes.</summary>
		public Visibility PaneModeMarkShown(PaneLayout layout, int panes) =>
			layout.PaneCount() >= panes ? Visibility.Visible : Visibility.Collapsed;

		public Visibility ShownWhenNot(bool value) => value ? Visibility.Collapsed : Visibility.Visible;

		public Visibility NoteVisibility(string? note) => string.IsNullOrEmpty(note) ? Visibility.Collapsed : Visibility.Visible;

		public double KeysOpacity(bool ready) => ready ? 1.0 : GreyedOpacity;

		// The note only re-runs the bind: it is raised whenever a pane goes up or down. One pane has nothing to tie.
		public double LinkOpacity(string? panesNote, int pane) =>
			ViewModel is { } vm && !vm.Radar.IsSinglePane && vm.PaneKeys.IsPaneLive(pane) ? 1.0 : GreyedOpacity;

		public string TiltLinkTip(bool linked) => linked
			? "Same tilt on every pane. Click to give each pane its own."
			: "Each pane has its own tilt. Click to tie them together.";

		public string UnloadText(RadarSiteRow? loaded) => loaded is null ? string.Empty : $"Unload {loaded.Id}";

		public Visibility UnloadVisibility(RadarSiteRow? loaded) => loaded is null ? Visibility.Collapsed : Visibility.Visible;

		// -- The loaded site's tick: the lists' selection. Set from code, not bound: a click moves the selection itself,
		// and a refused or repeated pick changes no property that would put it back. --
		private void OnLoaded(object sender, RoutedEventArgs e)
		{
			Watch(ViewModel?.SiteFavorites);
			MarkLoadedSite();
			ShowTiltLinkAccent();
			_uiSettings.ColorValuesChanged -= OnWindowsColorsChanged; // Loaded can come twice
			_uiSettings.ColorValuesChanged += OnWindowsColorsChanged;
		}

		private void OnUnloaded(object sender, RoutedEventArgs e)
		{
			Watch(null);
			_uiSettings.ColorValuesChanged -= OnWindowsColorsChanged;
		}

		// The accent changed in Windows, by hand or with the wallpaper. Raised off the UI thread.
		private void OnWindowsColorsChanged(UISettings sender, object args) => DispatcherQueue.TryEnqueue(ShowTiltLinkAccent);

		// The closed chain link = the LIVE Windows accent at full brightness: every channel is scaled by the same amount until
		// the strongest one is at its top, so the hue and its strength stay and only the brightness goes up. On the light
		// theme brighter would fade into the menu, so there it is the accent itself.
		private void ShowTiltLinkAccent()
		{
			var color = _uiSettings.GetColorValue(UIColorType.Accent);
			var strongest = Math.Max(color.R, Math.Max(color.G, color.B));
			if (ActualTheme == ElementTheme.Dark && strongest > 0)
			{
				var boost = (double)byte.MaxValue / strongest;
				color.R = (byte)Math.Round(color.R * boost);
				color.G = (byte)Math.Round(color.G * boost);
				color.B = (byte)Math.Round(color.B * boost);
			}
			((SolidColorBrush)Resources["RadarMenuTiltLinkBrush"]).Color = color;
		}

		private void OnFavoritesOpening(object? sender, object e) => MarkLoadedSite();

		// The Favorites line stays lit while its submenu is open, as a WinUI submenu item does.
		private void OnFavoritesOpened(object? sender, object e) =>
			VisualStateManager.GoToState(RadarMenuFavoritesButton, "SubMenuOpened", false);

		private void OnFavoritesClosed(object? sender, object e) =>
			VisualStateManager.GoToState(RadarMenuFavoritesButton, "SubMenuClosed", false);

		private void Watch(RadarSiteFavoritesViewModel? sites)
		{
			if (_watched is not null) { _watched.PropertyChanged -= OnSitesChanged; }
			_watched = sites;
			if (_watched is not null) { _watched.PropertyChanged += OnSitesChanged; }
		}

		private void OnSitesChanged(object? sender, PropertyChangedEventArgs e)
		{
			if (e.PropertyName is nameof(RadarSiteFavoritesViewModel.LoadedSite) or nameof(RadarSiteFavoritesViewModel.HasHomeListed))
			{
				MarkLoadedSite();
			}
		}

		private void MarkLoadedSite()
		{
			if (ViewModel?.SiteFavorites is not { } sites) { return; }
			var loaded = sites.LoadedSite;
			Mark(RadarMenuHomeList, loaded is null ? -1 : sites.HomeSites.IndexOf(loaded));
			Mark(RadarMenuFavoritesList, loaded is null ? -1 : sites.FavoriteSites.IndexOf(loaded));
		}

		// The submenu's list has no rows until it first opens, and an index past the end throws.
		private static void Mark(ListView list, int index)
		{
			if (index < list.Items.Count) { list.SelectedIndex = index; }
		}

		// Important: every click lands here, the already-loaded site included (that one re-flies). The list selects the
		// clicked row around this event, so the mark goes back on the next turn.
		private void OnSiteClick(object sender, ItemClickEventArgs e)
		{
			if (ViewModel is not { } vm || e.ClickedItem is not RadarSiteRow row) { return; }
			vm.SiteFavorites.Pick(row);
			RadarMenuFavoritesFlyout.Hide(); // the submenu closes, the menu stays
			DispatcherQueue.TryEnqueue(MarkLoadedSite);
		}

		// Unload = clicking the loaded site's own key (RadarSiteMenu's "Unload radar" does the same).
		private void OnUnloadClick(object sender, RoutedEventArgs e)
		{
			if (ViewModel?.SiteFavorites.LoadedSite is { } loaded)
			{
				ViewModel.Radar.OnRadarSiteClicked(loaded.Id);
			}
			Acted?.Invoke(this, EventArgs.Empty);
		}

		private void OnOpenAtlasClick(object sender, RoutedEventArgs e)
		{
			Acted?.Invoke(this, EventArgs.Empty);
			ViewModel?.OpenAtlasOnSites(); // a site-picker door: lands on Radar sites
		}
	}
}
