using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using Microsoft.Extensions.Logging;

namespace Anvil.Diagnostics
{
	// THEME TUNER, THE LIST: the side list of places and the rows beside it (layout B, the user's pick, 2026-12-19).
	//
	// - Nothing typed, Edited only off: the right side shows the SELECTED place.
	// - A filter or Edited only: it shows every place with a match. Choosing a place in the side list clears both.
	// - Shadows is a place with no brushes: its panel (ThemeTuner.Shadows.cs) shows instead of rows.
	public sealed partial class ThemeTuner
	{
		/// <summary>The side list, in the catalogue's order. Fixed: only the edited dots change.</summary>
		public IReadOnlyList<ThemeTunerPlace> Places { get; } = ThemeTunerCatalogue.Places.Select(p => new ThemeTunerPlace(p)).ToList();

		/// <summary>What the right side shows now. Important: a NEW collection for each opening of the window (see
		/// <see cref="ForgetList"/>); the window binds it once, when it loads.</summary>
		public ObservableCollection<ThemeTunerGroup> Groups { get; private set; } = new();

		/// <summary>
		/// Lets go of the list a closing window was showing. That window's list stays subscribed to the collection, and
		/// Anvil rescans whenever another window opens, so changing the same collection after the close calls into a dead
		/// window ("Unspecified error" from Groups.Clear when the Atlas opened; the Map Tuner's ForgetRows is the same rule).
		/// </summary>
		public void ForgetList()
		{
			Groups = new ObservableCollection<ThemeTunerGroup>();
			_logger.LogInformation("ThemeTuner: window closed, its list let go");
		}

		private ThemeTunerPlace? _selectedPlace;

		/// <summary>The place picked in the side list.</summary>
		public ThemeTunerPlace? SelectedPlace
		{
			get => _selectedPlace ??= Places[0];
			set
			{
				if (value is null || !SetProperty(ref _selectedPlace, value)) return; // a ListView writes null while it reloads
				Selected = null;
				UnnamedPick = null;
				ShowSelectedPlace();
			}
		}

		private string _filter = "";

		public string Filter
		{
			get => _filter;
			set { if (SetProperty(ref _filter, value ?? "")) Rebuild(); }
		}

		private bool _editedOnly;

		public bool EditedOnly
		{
			get => _editedOnly;
			set { if (SetProperty(ref _editedOnly, value)) Rebuild(); }
		}

		private bool _showsShadows;

		/// <summary>The Shadows panel is on the right side.</summary>
		public bool ShowsShadows
		{
			get => _showsShadows;
			private set => SetProperty(ref _showsShadows, value);
		}

		private string _emptyText = "";

		/// <summary>Why the right side is empty, or empty.</summary>
		public string EmptyText
		{
			get => _emptyText;
			private set => SetProperty(ref _emptyText, value);
		}

		/// <summary>Clears the filter and Edited only, so the right side is the selected place again.</summary>
		public void ShowSelectedPlace()
		{
			_filter = "";
			_editedOnly = false;
			OnPropertyChanged(nameof(Filter));
			OnPropertyChanged(nameof(EditedOnly));
			Rebuild();
		}

		// Shows a row's place with the row open in the editor (a pick).
		private void GoTo(ThemeTunerBrush row)
		{
			SelectedPlace = Places.First(p => p.Title == row.Place);
			ShowSelectedPlace();
			Selected = row;
		}

		/// <summary>Re-lists <see cref="Groups"/> from the rows (place, filter, Edited only).</summary>
		private void Rebuild()
		{
			Groups.Clear();
			bool searching = Filter.Length > 0 || EditedOnly;
			bool Has(string text) => text.Contains(Filter, StringComparison.OrdinalIgnoreCase);

			foreach (var place in searching ? Places : new[] { SelectedPlace! })
			{
				var rows = new List<ThemeTunerBrush>();
				var missing = new List<ThemeTunerPart>();
				foreach (var part in place.Info.Parts)
				{
					if (!Rows.TryGetValue(part.Id, out var row)) { missing.Add(part); continue; }
					if (Filter.Length > 0 && !Has(part.Name) && !Has(part.Key) && !Has(part.Paints) && !Has(place.Title)) continue;
					if (EditedOnly && !row.IsEdited) continue;
					rows.Add(row);
				}
				// While searching, a place is listed for its matches only.
				if (rows.Count == 0 && (searching || missing.Count == 0)) continue;
				Groups.Add(new ThemeTunerGroup(place.Title, place.Info.Note, searching ? "" : MissingText(missing), rows));
			}

			ShowsShadows = searching
				? (Filter.Length == 0 || Has("Shadows activity shadow strength depth falloff")) && (!EditedOnly || HasShadowEdits)
				: SelectedPlace!.IsShadows;
			EmptyText = Groups.Count > 0 || ShowsShadows ? "" : EditedOnly && Filter.Length == 0 ? "No edits in this theme." : "No part matches.";
			RefreshPlaces();
			UpdateFooter();
		}

		// A control's own brushes exist only once that control has been built.
		private static string MissingText(List<ThemeTunerPart> missing) => missing.Count == 0 ? ""
			: $"Not loaded yet: {string.Join(", ", missing.Select(p => p.Name))}. Open {string.Join(" and ", missing.Select(p => p.Source).Distinct())} in Anvil, then Rescan.";

		// The side list's dots. Read from the saved edits, so a place whose control isn't loaded still shows its dot.
		private void RefreshPlaces()
		{
			foreach (var place in Places)
			{
				place.IsEdited = place.IsShadows ? HasShadowEdits : place.Info.Parts.Any(p => Overrides.ContainsKey(p.Id));
			}
		}
	}
}
