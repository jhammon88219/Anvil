using System;
using System.ComponentModel;
using System.Linq;
using Anvil.Services;

namespace Anvil.ViewModels
{
	/// <summary>
	/// Makes every choice in the three temporal panes survive a restart: layer ticks, opacities and the
	/// two outlooks' pickers. <see cref="Attach"/> runs once from <see cref="MapViewModel"/>'s constructor -
	/// it RESTORES the saved values into the subsystem view models, then TRACKS their changes back into
	/// <see cref="AppSettings"/> (whose auto-save writes the file).
	/// </summary>
	/// <remarks>
	/// Important: RESTORE GOES THROUGH THE PUBLIC SETTERS, before the map is ready. That is safe because every one
	/// of them pushes to the map only once its VM's map-ready flag is up, and each VM's OnMapsReadyAsync
	/// replays its current state - the same path a user change made before map-ready takes.
	/// Important: TRACKING STARTS AFTER RESTORE, so restoring writes nothing back.
	/// Important: A setting that is null was never changed: the VM keeps its own default (see the note on these
	/// properties in AppSettings). Nothing here states a default.
	/// Important: Section open/closed state is NOT here - it is view state, kept by the windows through
	/// <see cref="MapViewModel.IsSectionExpanded"/> / <see cref="MapViewModel.SetSectionExpanded"/>.
	/// Important: ADD A CHOICE = an AppSettings property + one line in Restore + one case in Track.
	/// </remarks>
	internal static class TemporalPanePersistence
	{
		private const string NoneProduct = "None";

		public static void Attach(AppSettings s, RadarViewModel radar, WarningsViewModel warnings, WatchesViewModel watches,
			StormReportsViewModel reports, DamageSurveysViewModel damage, PastOutlookViewModel pastOutlook, OutlookViewModel outlook,
			StormCellsViewModel cells, PastAlertsViewModel pastAlerts, MesoDiscussionsViewModel discussions)
		{
			Restore(s, radar, warnings, watches, reports, damage, pastOutlook, outlook, cells, pastAlerts, discussions);
			Track(s, radar, warnings, watches, reports, damage, pastOutlook, outlook, cells, pastAlerts, discussions);
		}

		private static void Restore(AppSettings s, RadarViewModel radar, WarningsViewModel warnings, WatchesViewModel watches,
			StormReportsViewModel reports, DamageSurveysViewModel damage, PastOutlookViewModel pastOutlook, OutlookViewModel outlook,
			StormCellsViewModel cells, PastAlertsViewModel pastAlerts, MesoDiscussionsViewModel discussions)
		{
			if (s.RadarOpacity is double ro) { radar.RadarOpacity = Unit(ro); }
			if (s.ShowRadarLayer is bool rl) { radar.ShowRadarLayer = rl; }

			if (s.WarningsShowTornado is bool wt) { warnings.ShowTornado = wt; }
			if (s.WarningsShowSevere is bool ws) { warnings.ShowSevere = ws; }
			if (s.WarningsShowFlashFlood is bool wf) { warnings.ShowFlashFlood = wf; }
			if (s.WarningsShowMarine is bool wm) { warnings.ShowMarine = wm; }
			if (s.WarningsShowSnowSquall is bool wq) { warnings.ShowSnowSquall = wq; }
			if (s.WarningsOpacity is double wo) { warnings.Opacity = Unit(wo); }
			if (s.WarningsShowEnded is bool we) { warnings.ShowEndedList = we; }

			if (s.WatchesShowTornado is bool at) { watches.ShowTornado = at; }
			if (s.WatchesShowSevere is bool aS) { watches.ShowSevere = aS; }
			if (s.WatchesShowFlood is bool af) { watches.ShowFlashFlood = af; }
			if (s.WatchesOpacity is double ao) { watches.Opacity = Unit(ao); }

			if (s.StormReportsShowTornado is bool rt) { reports.ShowTornado = rt; }
			if (s.StormReportsShowWind is bool rw) { reports.ShowWind = rw; }
			if (s.StormReportsShowHail is bool rh) { reports.ShowHail = rh; }
			if (s.StormReportsOpacity is double rop) { reports.Opacity = Unit(rop); }

			if (s.DamageSurveysShowAreas is bool da) { damage.ShowAreas = da; }
			if (s.DamageSurveysShowTracks is bool dt) { damage.ShowTracks = dt; }
			if (s.DamageSurveysShowPoints is bool dp) { damage.ShowPoints = dp; }
			if (s.DamageSurveysOpacity is double dop) { damage.Opacity = Unit(dop); }

			if (s.StormCellsShowTracks is bool ct) { cells.ShowTracks = ct; }
			if (s.StormCellsShowTvs is bool cv) { cells.ShowTvs = cv; }
			if (s.StormCellsShowMeso is bool cm) { cells.ShowMeso = cm; }
			if (s.StormCellsShowHail is bool ch) { cells.ShowHail = ch; }
			if (s.StormCellsOpacity is double cop) { cells.Opacity = Unit(cop); }

			var pw = pastAlerts.Warnings;
			if (s.PastWarningsShowTornado is bool pwt) { pw.ShowTornado = pwt; }
			if (s.PastWarningsShowSevere is bool pws) { pw.ShowSevere = pws; }
			if (s.PastWarningsShowFlashFlood is bool pwf) { pw.ShowFlashFlood = pwf; }
			if (s.PastWarningsShowMarine is bool pwm) { pw.ShowMarine = pwm; }
			if (s.PastWarningsOpacity is double pwo) { pw.Opacity = Unit(pwo); }
			var pa = pastAlerts.Watches;
			if (s.PastWatchesShowTornado is bool pat) { pa.ShowTornado = pat; }
			if (s.PastWatchesShowSevere is bool pas) { pa.ShowSevere = pas; }
			if (s.PastWatchesShowFlood is bool paf) { pa.ShowFlashFlood = paf; }
			if (s.PastWatchesOpacity is double pao) { pa.Opacity = Unit(pao); }

			if (s.DiscussionsHiddenKinds is { } hidden) { discussions.RestoreHidden(hidden); }
			if (s.DiscussionsOpacity is double dso) { discussions.Opacity = Unit(dso); }

			// Past outlook: day FIRST - it cascades (rebuilds) the product and cycle lists the other two pick from.
			if (s.PastOutlookDay is int pd && pd >= 1 && pd <= pastOutlook.Days.Count) { pastOutlook.SelectedDayIndex = pd - 1; }
			if (s.PastOutlookProduct is string pp &&
				pastOutlook.ProductOptions.FirstOrDefault(o => ProductKey(o.Type) == pp) is { } pastOption)
			{
				pastOutlook.SelectedProductOption = pastOption;
			}
			if (s.PastOutlookCycle is int pc &&
				pastOutlook.CycleOptions.FirstOrDefault(o => o.Cycle == pc) is { } cycleOption)
			{
				pastOutlook.SelectedCycleOption = cycleOption;
			}
			if (s.PastOutlookOpacity is double po) { pastOutlook.Opacity = Unit(po); }
			if (s.PastOutlookShown is bool ps) { pastOutlook.IsShown = ps; }
			if (s.PastOutlookShowPreviousCycle is bool ppc) { pastOutlook.ShowPreviousCycle = ppc; }

			// Live outlook: day FIRST, for the same reason (picking a day also picks that day's default product).
			if (s.ForeCastOutlookDay is int fd && outlook.Days.FirstOrDefault(d => d.Day == fd) is { } dayOption)
			{
				outlook.SelectedDayOption = dayOption;
			}
			if (s.ForeCastOutlookProduct is string fp &&
				outlook.ProductOptions.FirstOrDefault(o => ProductKey(o.Product?.Type) == fp) is { } liveOption)
			{
				outlook.SelectedOption = liveOption;
			}
			if (s.ForeCastOutlookOpacity is double fo) { outlook.OutlookOpacity = Unit(fo); }
			if (s.ForeCastShowHatching is bool fh) { outlook.ShowHatching = fh; }
			if (s.ForeCastHatchOpacity is double fho) { outlook.HatchOpacity = Unit(fho); }
			if (s.ForeCastShowPreviousCycle is bool fpc) { outlook.ShowPreviousCycle = fpc; }
			if (s.ForeCastOutlookShown is bool fs) { outlook.IsShown = fs; }
		}

		private static void Track(AppSettings s, RadarViewModel radar, WarningsViewModel warnings, WatchesViewModel watches,
			StormReportsViewModel reports, DamageSurveysViewModel damage, PastOutlookViewModel pastOutlook, OutlookViewModel outlook,
			StormCellsViewModel cells, PastAlertsViewModel pastAlerts, MesoDiscussionsViewModel discussions)
		{
			radar.PropertyChanged += (_, e) =>
			{
				switch (e.PropertyName)
				{
					case nameof(RadarViewModel.RadarOpacity): s.RadarOpacity = radar.RadarOpacity; break;
					case nameof(RadarViewModel.ShowRadarLayer): s.ShowRadarLayer = radar.ShowRadarLayer; break;
				}
			};

			warnings.PropertyChanged += (_, e) =>
			{
				switch (e.PropertyName)
				{
					case nameof(PhenomOverlayViewModel.ShowTornado): s.WarningsShowTornado = warnings.ShowTornado; break;
					case nameof(PhenomOverlayViewModel.ShowSevere): s.WarningsShowSevere = warnings.ShowSevere; break;
					case nameof(PhenomOverlayViewModel.ShowFlashFlood): s.WarningsShowFlashFlood = warnings.ShowFlashFlood; break;
					case nameof(PhenomOverlayViewModel.ShowMarine): s.WarningsShowMarine = warnings.ShowMarine; break;
					case nameof(PhenomOverlayViewModel.ShowSnowSquall): s.WarningsShowSnowSquall = warnings.ShowSnowSquall; break;
					case nameof(PhenomOverlayViewModel.Opacity): s.WarningsOpacity = warnings.Opacity; break;
					case nameof(PhenomOverlayViewModel.ShowEndedList): s.WarningsShowEnded = warnings.ShowEndedList; break;
				}
			};

			watches.PropertyChanged += (_, e) =>
			{
				switch (e.PropertyName)
				{
					case nameof(PhenomOverlayViewModel.ShowTornado): s.WatchesShowTornado = watches.ShowTornado; break;
					case nameof(PhenomOverlayViewModel.ShowSevere): s.WatchesShowSevere = watches.ShowSevere; break;
					case nameof(PhenomOverlayViewModel.ShowFlashFlood): s.WatchesShowFlood = watches.ShowFlashFlood; break;
					case nameof(PhenomOverlayViewModel.Opacity): s.WatchesOpacity = watches.Opacity; break;
				}
			};

			reports.PropertyChanged += (_, e) =>
			{
				switch (e.PropertyName)
				{
					case nameof(StormReportsViewModel.ShowTornado): s.StormReportsShowTornado = reports.ShowTornado; break;
					case nameof(StormReportsViewModel.ShowWind): s.StormReportsShowWind = reports.ShowWind; break;
					case nameof(StormReportsViewModel.ShowHail): s.StormReportsShowHail = reports.ShowHail; break;
					case nameof(StormReportsViewModel.Opacity): s.StormReportsOpacity = reports.Opacity; break;
				}
			};

			damage.PropertyChanged += (_, e) =>
			{
				switch (e.PropertyName)
				{
					case nameof(DamageSurveysViewModel.ShowAreas): s.DamageSurveysShowAreas = damage.ShowAreas; break;
					case nameof(DamageSurveysViewModel.ShowTracks): s.DamageSurveysShowTracks = damage.ShowTracks; break;
					case nameof(DamageSurveysViewModel.ShowPoints): s.DamageSurveysShowPoints = damage.ShowPoints; break;
					case nameof(DamageSurveysViewModel.Opacity): s.DamageSurveysOpacity = damage.Opacity; break;
				}
			};

			cells.PropertyChanged += (_, e) =>
			{
				switch (e.PropertyName)
				{
					case nameof(StormCellsViewModel.ShowTracks): s.StormCellsShowTracks = cells.ShowTracks; break;
					case nameof(StormCellsViewModel.ShowTvs): s.StormCellsShowTvs = cells.ShowTvs; break;
					case nameof(StormCellsViewModel.ShowMeso): s.StormCellsShowMeso = cells.ShowMeso; break;
					case nameof(StormCellsViewModel.ShowHail): s.StormCellsShowHail = cells.ShowHail; break;
					case nameof(StormCellsViewModel.Opacity): s.StormCellsOpacity = cells.Opacity; break;
				}
			};

			// Discussion kinds persist as ONE list of hidden ids (see AppSettings), via the VM's own event.
			discussions.KindsChanged += (_, _) => s.DiscussionsHiddenKinds = discussions.HiddenKindIds;
			discussions.PropertyChanged += (_, e) =>
			{
				if (e.PropertyName == nameof(MesoDiscussionsViewModel.Opacity)) { s.DiscussionsOpacity = discussions.Opacity; }
			};

			// PastCast's OWN warning/watch choices - separate from NowCast's (the user may want different
			// layers over a replay than over today).
			var pastWarnings = pastAlerts.Warnings;
			pastWarnings.PropertyChanged += (_, e) =>
			{
				switch (e.PropertyName)
				{
					case nameof(PhenomOverlayViewModel.ShowTornado): s.PastWarningsShowTornado = pastWarnings.ShowTornado; break;
					case nameof(PhenomOverlayViewModel.ShowSevere): s.PastWarningsShowSevere = pastWarnings.ShowSevere; break;
					case nameof(PhenomOverlayViewModel.ShowFlashFlood): s.PastWarningsShowFlashFlood = pastWarnings.ShowFlashFlood; break;
					case nameof(PhenomOverlayViewModel.ShowMarine): s.PastWarningsShowMarine = pastWarnings.ShowMarine; break;
					case nameof(PhenomOverlayViewModel.Opacity): s.PastWarningsOpacity = pastWarnings.Opacity; break;
				}
			};
			var pastWatches = pastAlerts.Watches;
			pastWatches.PropertyChanged += (_, e) =>
			{
				switch (e.PropertyName)
				{
					case nameof(PhenomOverlayViewModel.ShowTornado): s.PastWatchesShowTornado = pastWatches.ShowTornado; break;
					case nameof(PhenomOverlayViewModel.ShowSevere): s.PastWatchesShowSevere = pastWatches.ShowSevere; break;
					case nameof(PhenomOverlayViewModel.ShowFlashFlood): s.PastWatchesShowFlood = pastWatches.ShowFlashFlood; break;
					case nameof(PhenomOverlayViewModel.Opacity): s.PastWatchesOpacity = pastWatches.Opacity; break;
				}
			};

			// Important: A day change CASCADES and raises product + cycle too, so all three land together.
			pastOutlook.PropertyChanged += (_, e) =>
			{
				switch (e.PropertyName)
				{
					case nameof(PastOutlookViewModel.SelectedDayOption):
					case nameof(PastOutlookViewModel.SelectedDayIndex):
						s.PastOutlookDay = pastOutlook.SelectedDayOption.Day; break;
					case nameof(PastOutlookViewModel.SelectedProductOption):
						s.PastOutlookProduct = ProductKey(pastOutlook.SelectedProductOption.Type); break;
					case nameof(PastOutlookViewModel.SelectedCycleOption):
						s.PastOutlookCycle = pastOutlook.SelectedCycleOption.Cycle; break;
					case nameof(PastOutlookViewModel.Opacity):
						s.PastOutlookOpacity = pastOutlook.Opacity; break;
					case nameof(PastOutlookViewModel.IsShown):
						s.PastOutlookShown = pastOutlook.IsShown; break;
					case nameof(PastOutlookViewModel.ShowPreviousCycle):
						s.PastOutlookShowPreviousCycle = pastOutlook.ShowPreviousCycle; break;
				}
			};

			outlook.PropertyChanged += (_, e) =>
			{
				switch (e.PropertyName)
				{
					case nameof(OutlookViewModel.SelectedDayOption):
						if (outlook.SelectedDayOption is { } day) { s.ForeCastOutlookDay = day.Day; }
						break;
					// Important: The product combo transiently NULLS its selection while the list swaps under a day
					// change - never save that; the real pick follows a moment later.
					case nameof(OutlookViewModel.SelectedOption):
						if (outlook.SelectedOption is { } option) { s.ForeCastOutlookProduct = ProductKey(option.Product?.Type); }
						break;
					case nameof(OutlookViewModel.OutlookOpacity): s.ForeCastOutlookOpacity = outlook.OutlookOpacity; break;
					case nameof(OutlookViewModel.ShowHatching): s.ForeCastShowHatching = outlook.ShowHatching; break;
					case nameof(OutlookViewModel.HatchOpacity): s.ForeCastHatchOpacity = outlook.HatchOpacity; break;
					case nameof(OutlookViewModel.ShowPreviousCycle): s.ForeCastShowPreviousCycle = outlook.ShowPreviousCycle; break;
					case nameof(OutlookViewModel.IsShown): s.ForeCastOutlookShown = outlook.IsShown; break;
				}
			};
		}

		// The persisted name of a product: the enum NAME, "None" for the off option.
		private static string ProductKey(Models.SpcOutlookType? type) => type?.ToString() ?? NoneProduct;

		// A hand-edited file can hold anything; an opacity outside 0-1 would push a nonsense value to the page.
		private static double Unit(double v) => double.IsFinite(v) ? Math.Clamp(v, 0, 1) : 1;

		/// <summary>
		/// The Tropical section's choices (shared by NowCast and PastCast, like the discussions): restore, then save as
		/// they change. Its own entry point so the long Attach signatures above don't grow for one subsystem.
		/// </summary>
		public static void AttachTropical(AppSettings s, TropicalViewModel tropical)
		{
			if (s.TropicalHiddenKinds is { } hidden) { tropical.RestoreHidden(hidden); }
			if (s.TropicalOpacity is double o) { tropical.Opacity = Unit(o); }

			tropical.KindsChanged += (_, _) => s.TropicalHiddenKinds = tropical.HiddenKindIds;
			tropical.PropertyChanged += (_, e) =>
			{
				if (e.PropertyName == nameof(TropicalViewModel.Opacity)) { s.TropicalOpacity = tropical.Opacity; }
			};
		}

		/// <summary>
		/// ForeCast's Short Range section: the box, product, tracks mode and opacity. Important: The RUN is not persisted - a held
		/// earlier run is a look at a moment, and next launch "Latest" is what is wanted (the outlook Cycle's rule).
		/// </summary>
		public static void AttachShortRange(AppSettings s, ShortRangeViewModel shortRange)
		{
			if (s.ShortRangeShown is bool shown) { shortRange.IsShown = shown; }
			shortRange.RestoreProduct(s.ShortRangeProduct);
			if (s.ShortRangeTracks is { } tracks) { shortRange.TracksToken = tracks; }
			if (s.ShortRangeExtended is bool extended) { shortRange.IsExtended = extended; }
			if (s.ShortRangeOpacity is double o) { shortRange.Opacity = Unit(o); }
			if (s.ShortRangeCompare is bool compare) { shortRange.IsComparing = compare; }

			shortRange.ProductChanged += (_, _) =>
			{
				s.ShortRangeProduct = shortRange.ProductId;
				s.ShortRangeTracks = shortRange.TracksToken;
				s.ShortRangeExtended = shortRange.IsExtended;
			};
			shortRange.PropertyChanged += (_, e) =>
			{
				if (e.PropertyName == nameof(ShortRangeViewModel.IsShown)) { s.ShortRangeShown = shortRange.IsShown; }
				else if (e.PropertyName == nameof(ShortRangeViewModel.Opacity)) { s.ShortRangeOpacity = shortRange.Opacity; }
				else if (e.PropertyName == nameof(ShortRangeViewModel.IsComparing)) { s.ShortRangeCompare = shortRange.IsComparing; }
			};
		}
	}
}
