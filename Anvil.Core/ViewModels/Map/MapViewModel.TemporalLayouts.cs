using System;
using System.Collections.Generic;
using System.Linq;
using Anvil.Models;
using Anvil.Services;

namespace Anvil.ViewModels
{
	/// <summary>
	/// A LAYOUT PER MODE COMBO (2026-12-24, the user's call): NowCast, ForeCast, the two together and PastCast each remember where
	/// their sections are and how big.
	/// </summary>
	/// <remarks>
	/// <para>
	/// THE LIVE SETTINGS ARE THE LAYOUT ON SCREEN (DockLayout), saved on every change as before, and
	/// AppSettings.TemporalLayoutKey says whose they are. Changing combo puts them away under that key and brings the new
	/// combo's own back. So nothing needs saving "in time": a crash loses nothing.
	/// </para>
	/// <para>
	/// THE FIRST TIME in a combo nothing is brought back: it starts from what is there. A layout holds only its own combo's
	/// sections and those every combo has (the radar console, the map...), so the others keep what they had last.
	/// </para>
	/// <para>
	/// NAMED LAYOUTS (canvas option 11A, the user's pick, 2026-12-28): one name covers every combo, so changing mode stays in it. All
	/// of the above is the CURRENT name's. Picking another replaces every combo's layout at once (DragDock's DockNamedLayouts).
	/// </para>
	/// <para>
	/// SHARED BY ALL, on purpose: layer ticks, opacity, order, open rows, and the order of the warning cards.
	/// </para>
	/// <para>
	/// Important: THE REMEMBERED LAYOUT WINS (the user's call): a section that was hidden stays hidden when its mode comes on. View
	/// brings it back.
	/// </para>
	/// </remarks>
	public sealed partial class MapViewModel
	{
		/// <summary>NowCast is off only because a forecast model draws, and comes back when it stops (NowCast and MODEL). Its sections
		/// keep their place meanwhile, dimmed, so the layout does not change under the user.</summary>
		public bool IsNowCastPaused => _resumeNowCastAfterModel && !_isNowCast && !IsPastCast;

		// Whether a mode's sections are laid out: it runs, or it is NowCast and only paused.
		private bool HasSections(TemporalMode which) => which switch
		{
			TemporalMode.Past => IsPastCast,
			TemporalMode.Now => IsNowCast || IsNowCastPaused,
			_ => IsForeCast,
		};

		private string? CurrentLayoutKey =>
			TemporalLayoutKeys.For(IsPastCast, HasSections(TemporalMode.Now), IsForeCast);

		// DragDock keeps the sections of every combo and switches between them. Its keys are the combos' (TemporalLayoutKeys).
		private DragDock.DockLayoutSet _temporalLayouts = null!; // the constructor's CreateTemporalLayouts

		private void CreateTemporalLayouts()
		{
			var s = _settingsService.Settings;
			_temporalLayouts = new DragDock.DockLayoutSet(DockLayout, key => SectionsOf(key).Concat(EveryModesSections).Select(i => i.Id));
			_temporalLayouts.Load(s.TemporalLayoutKey, s.TemporalLayouts.Where(l => l.Value is not null).Select(l => KeyValuePair.Create(
				l.Key, l.Value.Sections ?? new DragDock.DockLayoutState(DragDock.DockLayoutState.CurrentVersion, new()))));
			_temporalLayouts.Switched += OnTemporalLayoutSwitched;

			var named = new DragDock.DockNamedLayouts(DockLayout, _temporalLayouts, "Default");
			named.Load(s.NamedLayouts);
			named.Changed += (_, _) => OnNamedLayoutsChanged(named);
			NamedLayouts = new NamedLayoutsViewModel(named);
		}

		/// <summary>The user's named layouts: the Layouts menu.</summary>
		public NamedLayoutsViewModel NamedLayouts { get; private set; } = null!; // CreateTemporalLayouts

		// Another name on screen, or a copy saved: what each combo remembers may be another layout's now. What is on screen was saved
		// as it moved (OnDockLayoutChanged).
		private void OnNamedLayoutsChanged(DragDock.DockNamedLayouts named)
		{
			var s = _settingsService.Settings;
			s.TemporalLayouts = _temporalLayouts.Remembered.ToDictionary(r => r.Key, r => new TemporalLayout { Sections = r.Value });
			s.NamedLayouts = named.ToState();
		}

		private void SwitchTemporalLayout(string? key)
		{
			if (_shuttingDown || key is null) { return; }
			_temporalLayouts.Switch(key);
		}

		// The old combo's sections are put away: save them.
		private void OnTemporalLayoutSwitched(object? sender, DragDock.DockLayoutSwitchedEventArgs e)
		{
			var s = _settingsService.Settings;
			if (e.OldKey.Length > 0)
			{
				s.TemporalLayouts = new Dictionary<string, TemporalLayout>(s.TemporalLayouts)
				{
					[e.OldKey] = new TemporalLayout { Sections = _temporalLayouts.Remembered[e.OldKey] },
				};
			}
			s.TemporalLayoutKey = e.NewKey;
		}

		// The sections that belong to no single mode: in every combo's layout.
		private IEnumerable<DragDock.DockItem> EveryModesSections => [ProductsAndTiltsDock, MapToolsDock, RadarConsoleDock, MapDock];

		private IEnumerable<DragDock.DockItem> SectionsOf(string key) => TemporalLayoutKeys.Modes(key).SelectMany(SectionsOf);

		private IEnumerable<DragDock.DockItem> SectionsOf(TemporalMode mode) => mode switch
		{
			TemporalMode.Past => [PastCastCastingDock, PastCastSelectedDetailsDock, PastCastLayersDock, PastCastActivityDock],
			TemporalMode.Now => [WarningCardsDock, NowCastSelectedDetailsDock, NowCastLayersDock, NowCastActivityDock],
			_ => [ForeCastLayersDock, ForeCastActivityDock],
		};

		// A section goes while its mode is off (or waits its turn at launch) and comes back with it. The ones LEAVING go before the
		// layout changes, the ones coming after it, so none is seen at another combo's place.
		private void SetSectionsAvailable(bool leavingOnly)
		{
			foreach (var mode in new[] { TemporalMode.Past, TemporalMode.Now, TemporalMode.Fore })
			{
				var here = HasSections(mode) && !IsHeldAtLaunch(mode);
				if (leavingOnly && here) { continue; }
				foreach (var section in SectionsOf(mode)) { section.IsAvailable = here; }
			}
		}

		private bool IsHeldAtLaunch(TemporalMode mode) => mode switch
		{
			TemporalMode.Past => _launchHeld.Past,
			TemporalMode.Now => _launchHeld.Now,
			_ => _launchHeld.Fore,
		};

		/// <summary>The Layouts menu's "Reset this layout" is enabled: a mode runs, so there is a layout.</summary>
		public bool CanResetTemporalLayout => CurrentLayoutKey is not null;

		/// <summary>The running combo's name, for the question before the reset.</summary>
		public string TemporalLayoutName => TemporalLayoutKeys.Name(CurrentLayoutKey ?? "");

		/// <summary>Puts the running combo back to how it first came, in the layout on screen: every section docked at its normal size. The other combos and the other named layouts are left alone.</summary>
		public void ResetTemporalLayout()
		{
			if (CurrentLayoutKey is not null) { _temporalLayouts.Reset(); }
		}
	}
}
