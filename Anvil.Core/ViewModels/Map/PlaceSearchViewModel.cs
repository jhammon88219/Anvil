using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Threading;
using System.Threading.Tasks;
using Anvil.Models;
using Anvil.Services;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Anvil.ViewModels
{
	/// <summary>
	/// The map-tools tier's place search: gazetteer suggestions per keystroke, the online geocoder on Enter
	/// when the gazetteer has nothing, and a fly-to + pin for the place found. The pin itself is a
	/// <see cref="MarkersViewModel"/> marker (kind <see cref="MarkerKind.SearchResult"/>).
	/// </summary>
	/// <remarks>
	/// Important: The ONLINE path is reachable only from <see cref="SubmitAsync"/>. Wiring it to text changes would
	/// breach Nominatim's no-autocomplete policy - see <see cref="IPlaceSearchService.SearchOnlineAsync"/>.
	/// Important: Clearing the box is how the pin comes off: an empty query removes it. There is no other remove
	/// control while the Selected Marker window is still pending re-add.
	/// </remarks>
	public sealed class PlaceSearchViewModel : ObservableObject
	{
		private readonly IPlaceSearchService _search;
		private readonly MarkersViewModel _markers;
		private CancellationTokenSource? _onlineCts;

		public PlaceSearchViewModel(IPlaceSearchService search, MarkersViewModel markers)
		{
			_search = search;
			_markers = markers;
		}

		/// <summary>The rows under the search box. One instance for the VM's life - the view binds it once.</summary>
		public ObservableCollection<PlaceResult> Suggestions { get; } = new();

		private string _statusText = string.Empty;

		/// <summary>"Searching online..." / "No places match ..." / "Pick a place"; empty when there's nothing to say. NOT SHOWN
		/// anywhere for now (2026-10-16): it was the bar's activity slot (BarActivityViewModel.WatchPlaceSearch, unhooked in
		/// MapViewModel), which moved to the temporal panes' activity expanders. Not beside the box - the box's row must end on the
		/// temporal keys' right edge (the section rules), and a variable-width line can't.</summary>
		public string StatusText
		{
			get => _statusText;
			private set
			{
				if (SetProperty(ref _statusText, value))
				{
					OnPropertyChanged(nameof(HasStatus));
					OnPropertyChanged(nameof(IsSearchingOnline));
				}
			}
		}

		public bool HasStatus => _statusText.Length > 0;

		private const string SearchingOnlineText = "Searching online…";

		/// <summary>The online geocoder is running (the only status that is work in PROGRESS; the others are results).</summary>
		public bool IsSearchingOnline => _statusText == SearchingOnlineText;

		/// <summary>The online search came back with nothing.</summary>
		public bool FoundNothing { get; private set; }

		private string _queryText = string.Empty;

		/// <summary>
		/// The box's text, bound ONE-WAY. Raised only when a pin lands (its name goes in the box, so the box's
		/// X is what takes it off - for a saved-event pin too); the user's own typing is recorded SILENTLY, so
		/// the next pin always differs from the field and reaches the box, and typing is never echoed back.
		/// </summary>
		public string QueryText => _queryText;

		/// <summary>The user edited the text: refresh the gazetteer rows. An empty box removes the pin.</summary>
		public void UpdateSuggestions(string? text)
		{
			_queryText = text ?? string.Empty;
			CancelOnline();
			StatusText = string.Empty;
			ReplaceSuggestions(_search.Suggest(text));
			if (string.IsNullOrWhiteSpace(text))
			{
				_markers.RemovePlaceMarker();
				_eventPin = null;
			}
		}

		/// <summary>
		/// Enter or a row click. A chosen row flies there; otherwise the best gazetteer match does; otherwise the
		/// query goes online - one online hit flies straight there, several become the rows to pick from.
		/// </summary>
		/// <returns>The place flown to, or null when nothing was (no match, or several online rows to pick).</returns>
		public async Task<PlaceResult?> SubmitAsync(string? text, PlaceResult? chosen)
		{
			if (chosen is not null)
			{
				await GoAsync(chosen);
				return chosen;
			}
			if (string.IsNullOrWhiteSpace(text))
			{
				return null;
			}

			var offline = _search.Suggest(text, 1);
			if (offline.Count > 0)
			{
				await GoAsync(offline[0]);
				return offline[0];
			}

			CancelOnline();
			var cts = _onlineCts = new CancellationTokenSource();
			FoundNothing = false;
			StatusText = SearchingOnlineText;
			try
			{
				var online = await _search.SearchOnlineAsync(text, cts.Token);
				if (cts.IsCancellationRequested)
				{
					return null;
				}
				switch (online.Count)
				{
					case 0:
						ReplaceSuggestions(Array.Empty<PlaceResult>());
						FoundNothing = true;
						StatusText = $"No places match \"{text.Trim()}\"";
						return null;
					case 1:
						await GoAsync(online[0]);
						return online[0];
					default:
						ReplaceSuggestions(online);
						StatusText = "Pick a place";
						return null;
				}
			}
			catch (OperationCanceledException)
			{
				return null; // superseded by a newer edit or submit
			}
		}

		/// <summary>
		/// Pins the town a PastCast saved event is named for ("Moore, OK"; a hyphenated "El Reno-Piedmont, OK"
		/// -> its FIRST town) exactly as the box would, flying there at <paramref name="zoom"/>.
		/// </summary>
		/// <remarks>Important: The row pinned must BE that town (name + state), never merely the best-ranked row -
		/// a name that only looks like "Town, ST" must pin nothing rather than a near miss. Gazetteer first; the
		/// online geocoder only when it has no such row (a checkout without the generated gazetteer is
		/// online-only). One click = one lookup, a submit in Nominatim's terms, never autocomplete. A newer
		/// pick, submit or edit in the box cancels a lookup still in flight.</remarks>
		/// <returns>False when the name isn't a known town; nothing on the map or in the box changes.</returns>
		public async Task<bool> ShowNamedPlaceAsync(string? name, double zoom)
		{
			CancelOnline();
			if (NamedTown(name) is not { } town)
			{
				return false;
			}
			var place = FirstExact(_search.Suggest(town, 1), town);
			if (place is null)
			{
				var cts = _onlineCts = _eventLookup = new CancellationTokenSource();
				try
				{
					place = FirstExact(await _search.SearchOnlineAsync(town, cts.Token), town);
				}
				catch (OperationCanceledException)
				{
					return false;
				}
				if (cts.IsCancellationRequested || place is null)
				{
					return false;
				}
			}
			ReplaceSuggestions(Array.Empty<PlaceResult>());
			await GoAsync(place, zoom);
			_eventPin = place.Display;
			return true;
		}

		/// <summary>
		/// PastCast's Clear: takes off the pin a saved-event pick dropped (<see cref="ShowNamedPlaceAsync"/>) and
		/// empties the box. Important: ONLY that pin - a place the user searched for themselves stays; and the box is left
		/// alone if they have typed over the event's name since. A town lookup still in flight is cancelled.
		/// </summary>
		public void ClearEventPlace()
		{
			if (_onlineCts is not null && ReferenceEquals(_onlineCts, _eventLookup))
			{
				CancelOnline();
			}
			if (_eventPin is not { } name)
			{
				return;
			}
			_eventPin = null;
			_markers.RemovePlaceMarker();
			if (string.Equals(_queryText, name, StringComparison.Ordinal))
			{
				_queryText = string.Empty;
				OnPropertyChanged(nameof(QueryText));
				ReplaceSuggestions(Array.Empty<PlaceResult>());
				StatusText = string.Empty;
			}
		}

		// The name of the pin a saved event dropped, while that pin is still the one on the map; null once any
		// other pin replaces it or the box's X removes it. _eventLookup = that pick's online lookup, if any.
		private string? _eventPin;
		private CancellationTokenSource? _eventLookup;

		private static PlaceResult? FirstExact(IReadOnlyList<PlaceResult> places, string town)
		{
			foreach (var p in places)
			{
				if (string.Equals(p.Display, town, StringComparison.OrdinalIgnoreCase))
				{
					return p;
				}
			}
			return null;
		}

		// "Town, ST" -> itself; "Town-Other Town, ST" -> "Town, ST"; anything without a 2-letter state -> null.
		internal static string? NamedTown(string? name)
		{
			var comma = name?.LastIndexOf(',') ?? -1;
			if (comma <= 0)
			{
				return null;
			}
			var state = name![(comma + 1)..].Trim();
			var town = name[..comma].Split('-')[0].Trim();
			return state.Length == 2 && town.Length > 0 ? $"{town}, {state}" : null;
		}

		private async Task GoAsync(PlaceResult place, double? zoom = null)
		{
			CancelOnline();
			_eventPin = null; // any new pin replaces the event's (ShowNamedPlaceAsync re-marks its own after)
			StatusText = string.Empty;
			_queryText = place.Display;
			OnPropertyChanged(nameof(QueryText));
			await _markers.ShowPlaceAsync(place, zoom);
		}

		private void CancelOnline()
		{
			_onlineCts?.Cancel();
			_onlineCts = null;
		}

		private void ReplaceSuggestions(IReadOnlyList<PlaceResult> places)
		{
			Suggestions.Clear();
			foreach (var p in places)
			{
				Suggestions.Add(p);
			}
		}
	}
}
