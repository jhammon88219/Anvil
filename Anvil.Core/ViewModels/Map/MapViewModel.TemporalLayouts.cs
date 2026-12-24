using System;
using System.Collections.Generic;
using System.Linq;
using Anvil.Models;
using Anvil.Services;

namespace Anvil.ViewModels
{
	/// <summary>
	/// A LAYOUT PER MODE COMBO (2026-12-24, the user's call): NowCast, ForeCast, the two together and PastCast each remember where
	/// their sections are, their heights, and which panes are hidden or minimized.
	/// </summary>
	/// <remarks>
	/// <para>
	/// THE LIVE SETTINGS ARE THE LAYOUT ON SCREEN (DockLayout, the pane flags, the heights), saved on every change as before, and
	/// AppSettings.TemporalLayoutKey says whose they are. Changing combo puts them away under that key and brings the new
	/// combo's own back. So nothing needs saving "in time": a crash loses nothing.
	/// </para>
	/// <para>
	/// THE FIRST TIME in a combo nothing is brought back: it starts from what is there. A layout holds only its own combo's
	/// sections, so the others keep what they had last.
	/// </para>
	/// <para>
	/// SHARED BY ALL, on purpose: layer ticks, opacity, order, open rows, and the order of the warning cards.
	/// </para>
	/// <para>
	/// Important: THE REMEMBERED LAYOUT WINS (the user's call): a pane that was hidden stays hidden when its mode comes on. View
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

		/// <summary>A layout was brought back or reset: a view that holds a height of its own reads it again.</summary>
		public event EventHandler? TemporalLayoutApplied;

		// Several sections move at once: the panes are worked out after the last one, not between.
		private bool _applyingTemporalLayout;

		private void SwitchTemporalLayout(string? key)
		{
			var s = _settingsService.Settings;
			if (_shuttingDown || key is null || s.TemporalLayoutKey == key) { return; }

			var layouts = new Dictionary<string, TemporalLayout>(s.TemporalLayouts);
			if (s.TemporalLayoutKey.Length > 0) { layouts[s.TemporalLayoutKey] = TakeTemporalLayout(s.TemporalLayoutKey); }
			s.TemporalLayouts = layouts;
			s.TemporalLayoutKey = key;
			if (layouts.TryGetValue(key, out var remembered) && remembered is not null) { ApplyTemporalLayout(key, remembered); }
		}

		private TemporalLayout TakeTemporalLayout(string key)
		{
			var s = _settingsService.Settings;
			var ids = SectionsOf(key).Select(i => i.Id).ToHashSet();
			var all = DockLayout.Save();
			return new TemporalLayout
			{
				Sections = new DragDock.DockLayoutState(all.Version,
					all.Items.Where(i => ids.Contains(i.Key)).ToDictionary(i => i.Key, i => i.Value)),
				Panes = TemporalLayoutKeys.Modes(key).ToDictionary(m => m.ToString(), m => new TemporalPaneState(IsHiddenFlag(m), IsMinimizedFlag(m))),
				WarningCardsHeight = s.NowCastWarningCardsHeight,
				WarningCardsCollapsed = s.NowCastWarningCardsCollapsed,
				SelectedDetailsHeight = s.SelectedDetailsHeight,
				SelectedDetailsCollapsed = s.SelectedDetailsCollapsed,
			};
		}

		private void ApplyTemporalLayout(string key, TemporalLayout layout)
		{
			var s = _settingsService.Settings;
			var modes = TemporalLayoutKeys.Modes(key);
			_applyingTemporalLayout = true;
			try
			{
				DockLayout.Load(layout.Sections);
				foreach (var mode in modes)
				{
					var pane = layout.Panes?.GetValueOrDefault(mode.ToString());
					SetPaneHidden(mode, pane?.Hidden ?? false);
					SetPaneMinimized(mode, pane?.Minimized ?? false);
				}
				if (modes.Contains(TemporalMode.Now))
				{
					s.NowCastWarningCardsHeight = layout.WarningCardsHeight;
					s.NowCastWarningCardsCollapsed = layout.WarningCardsCollapsed;
				}
				if (modes.Contains(TemporalMode.Now) || modes.Contains(TemporalMode.Past))
				{
					s.SelectedDetailsHeight = layout.SelectedDetailsHeight;
					s.SelectedDetailsCollapsed = layout.SelectedDetailsCollapsed;
				}
			}
			finally { _applyingTemporalLayout = false; }
			RefreshPanes();
			TemporalLayoutApplied?.Invoke(this, EventArgs.Empty);
		}

		private IEnumerable<DragDock.DockItem> SectionsOf(string key) => TemporalLayoutKeys.Modes(key).SelectMany(SectionsOf);

		private IEnumerable<DragDock.DockItem> SectionsOf(TemporalMode mode) => mode switch
		{
			TemporalMode.Past => [PastCastSelectedDetailsDock, PastCastLayersDock],
			TemporalMode.Now => [WarningCardsDock, NowCastSelectedDetailsDock, NowCastLayersDock],
			_ => [ForeCastLayersDock],
		};

		// A floating section closes while its mode is off and comes back with it. The ones LEAVING go before the layout changes, the
		// ones coming after it, so no window is seen at another combo's place.
		private void SetSectionsAvailable(bool leavingOnly)
		{
			foreach (var mode in new[] { TemporalMode.Past, TemporalMode.Now, TemporalMode.Fore })
			{
				var here = HasSections(mode);
				if (leavingOnly && here) { continue; }
				foreach (var section in SectionsOf(mode)) { section.IsAvailable = here; }
			}
		}

		/// <summary>View's "Reset this layout" is enabled: a mode runs, so there is a layout.</summary>
		public bool CanResetTemporalLayout => CurrentLayoutKey is not null;

		/// <summary>The running combo's name, for the question before the reset.</summary>
		public string TemporalLayoutName => TemporalLayoutKeys.Name(CurrentLayoutKey ?? "");

		/// <summary>Puts the running combo's layout back to how it first came: every section docked at its normal height, its panes shown at
		/// full width. The other combos' layouts are left alone.</summary>
		public void ResetTemporalLayout()
		{
			if (CurrentLayoutKey is not { } key) { return; }
			var docked = new DragDock.DockLayoutItemState(DragDock.DockItemState.Docked, DragDock.DockItemState.Docked, null);
			ApplyTemporalLayout(key, new TemporalLayout
			{
				Sections = new DragDock.DockLayoutState(DragDock.DockLayoutState.CurrentVersion,
					SectionsOf(key).ToDictionary(i => i.Id, _ => docked)),
			});
		}
	}
}
