using System;
using System.Collections.Generic;
using System.Linq;

namespace DragDock
{
	/// <summary>
	/// The user's own layouts, each under a name. One is current. A name covers EVERY key of a <see cref="DockLayoutSet"/>, so
	/// switching keys stays in the same named layout.
	/// </summary>
	/// <remarks>
	/// <para>
	/// AUTO-SAVED (<see cref="IsAutoSaved"/>, how it starts): what the user moves belongs to the current layout at once, and
	/// <see cref="HasChanges"/> is never true. Otherwise a layout changes only by <see cref="Save"/>, <see cref="GoBack"/> brings
	/// it back, and <see cref="Pick"/> drops what was not saved: an app asks first.
	/// </para>
	/// <para>
	/// ONE IS THE DEFAULT, always there: it cannot be renamed or deleted. It can be moved, rearranged and replaced like the others.
	/// </para>
	/// <para>
	/// WHAT COUNTS AS A CHANGE: where an item is, its size, shut or not, hidden or floating, and a floating window's frame. Not
	/// which tab is in front, and not a key visited for the first time: that starts from what is on screen, and is taken as saved.
	/// </para>
	/// <para>
	/// SAVING: store <see cref="ToState"/> whenever <see cref="Changed"/> is raised, together with the set's
	/// <see cref="DockLayoutSet.Remembered"/>. What is on screen is still <see cref="DockLayout.Save"/>'s, saved as it changes, so
	/// changes the user has not saved are there again at the next start.
	/// </para>
	/// </remarks>
	public sealed class DockNamedLayouts
	{
		private readonly DockLayout _layout;
		private readonly DockLayoutSet _set;
		private readonly string _defaultName;
		private readonly List<DockNamedLayout> _all = new();
		private bool _isAutoSaved = true;
		private bool _isBusy;
		// The key being switched to was as saved, so what comes on screen for it is what is saved.
		private bool _isAsSaved;

		/// <summary>Makes the list with only the default layout in it.</summary>
		/// <param name="layout">The layout the set arranges.</param>
		/// <param name="set">What a name covers all of.</param>
		/// <param name="defaultName">The default layout's name.</param>
		public DockNamedLayouts(DockLayout layout, DockLayoutSet set, string defaultName)
		{
			_layout = layout ?? throw new ArgumentNullException(nameof(layout));
			_set = set ?? throw new ArgumentNullException(nameof(set));
			if (string.IsNullOrWhiteSpace(defaultName)) throw new ArgumentException("The default layout needs a name.", nameof(defaultName));
			_defaultName = defaultName;
			_all.Add(Current = new DockNamedLayout(defaultName, isDefault: true));

			_layout.Changed += (_, _) => OnMoved();
			_layout.Tree.Changed += (_, _) => OnMoved();
			_layout.Floats.Changed += (_, _) => OnMoved();
			_layout.Arranged += (_, _) => OnMoved();
			_layout.Forgetting += OnForgetting; // after the set, which was made before this and has let go of it by now
			_set.Switched += OnSwitched;
			_set.Applied += OnApplied;
		}

		/// <summary>Every layout, in the user's order.</summary>
		public IReadOnlyList<DockNamedLayout> All => _all;

		/// <summary>The one on screen.</summary>
		public DockNamedLayout Current { get; private set; }

		/// <summary>The current layout differs from what was saved, for any key. Never true while <see cref="IsAutoSaved"/>.</summary>
		public bool HasChanges { get; private set; }

		/// <summary>What the user moves is saved in the current layout as it happens. Turning it on keeps the changes there are.</summary>
		public bool IsAutoSaved
		{
			get => _isAutoSaved;
			set
			{
				if (_isAutoSaved == value) return;
				if (!value) Current.Saved = _set.TakeAll();
				_isAutoSaved = value;
				Finish();
			}
		}

		/// <summary>The list, the current layout, <see cref="HasChanges"/> or <see cref="IsAutoSaved"/> changed. The app saves here.</summary>
		public event EventHandler? Changed;

		/// <summary>The layout with this name, whatever its capitals, or null.</summary>
		public DockNamedLayout? Find(string? name) =>
			_all.FirstOrDefault(l => string.Equals(l.Name, name?.Trim(), StringComparison.CurrentCultureIgnoreCase));

		/// <summary>Brings a layout on screen. Changes that were not saved are gone.</summary>
		public void Pick(DockNamedLayout layout)
		{
			if (layout == Current || !_all.Contains(layout)) return;
			KeepAutoSaved();
			Current = layout;
			BringBack();
		}

		/// <summary>Saves what is on screen, and every other key's arrangement, in the current layout.</summary>
		public void Save()
		{
			Current.Saved = _set.TakeAll();
			Finish();
		}

		/// <summary>Saves what is on screen under a name and makes that layout current. One that has the name already is replaced.</summary>
		/// <exception cref="ArgumentException">The name is empty.</exception>
		public DockNamedLayout SaveAs(string name)
		{
			if (string.IsNullOrWhiteSpace(name)) throw new ArgumentException("A layout needs a name.", nameof(name));
			KeepAutoSaved();
			if (Find(name) is not { } layout) _all.Add(layout = new DockNamedLayout(name.Trim(), isDefault: false));
			Current = layout;
			Save();
			return layout;
		}

		/// <summary>Puts the current layout back to what was saved.</summary>
		public void GoBack()
		{
			if (HasChanges) BringBack();
		}

		/// <summary>True if a layout can have this name: not empty, and no other one's.</summary>
		public bool CanRename(DockNamedLayout layout, string? name) =>
			!layout.IsDefault && !string.IsNullOrWhiteSpace(name) && (Find(name) is not { } taken || taken == layout);

		/// <summary>Gives a layout another name.</summary>
		/// <returns>False if it cannot have it (<see cref="CanRename"/>), and nothing changed.</returns>
		public bool Rename(DockNamedLayout layout, string? name)
		{
			if (!CanRename(layout, name)) return false;
			layout.Name = name!.Trim();
			Finish();
			return true;
		}

		/// <summary>Deletes a layout. The default comes on screen if it was the current one.</summary>
		/// <returns>False for the default, which stays.</returns>
		public bool Delete(DockNamedLayout layout)
		{
			if (layout.IsDefault || !_all.Remove(layout)) return false;
			if (layout != Current)
			{
				Finish();
				return true;
			}
			Current = _all.First(l => l.IsDefault);
			BringBack();
			return true;
		}

		/// <summary>Moves a layout one place up or down the list.</summary>
		public void Move(DockNamedLayout layout, bool up)
		{
			var from = _all.IndexOf(layout);
			var to = from + (up ? -1 : 1);
			if (from < 0 || to < 0 || to >= _all.Count) return;
			(_all[from], _all[to]) = (_all[to], _all[from]);
			Finish();
		}

		// -- SAVED DATA --

		/// <summary>The list as data to store.</summary>
		public DockNamedLayoutsState ToState() => new()
		{
			CurrentName = Current.Name,
			IsAutoSaved = _isAutoSaved,
			Layouts = _all.Select(l => new DockNamedLayoutState { Name = l.Name, IsDefault = l.IsDefault, Arrangements = new(l.Saved) }).ToList(),
		};

		/// <summary>Takes saved data in. Moves nothing and raises nothing: call it once the layout and the set have theirs. Null = never saved,
		/// so all there is belongs to the default. Damaged entries are dropped.</summary>
		public void Load(DockNamedLayoutsState? state)
		{
			_all.Clear();
			foreach (var saved in state?.Layouts ?? [])
			{
				if (saved is null) continue;
				var isDefault = saved.IsDefault && !_all.Any(l => l.IsDefault);
				var name = isDefault ? _defaultName : saved.Name?.Trim();
				if (string.IsNullOrEmpty(name) || Find(name) is not null) continue;
				var kept = (saved.Arrangements ?? new()).Where(a => !string.IsNullOrEmpty(a.Key) && a.Value?.Items is not null);
				_all.Add(new DockNamedLayout(name, isDefault) { Saved = kept.ToDictionary(a => a.Key, a => a.Value, StringComparer.Ordinal) });
			}
			if (!_all.Any(l => l.IsDefault))
			{
				if (Find(_defaultName) is { } namesake) _all.Remove(namesake);
				_all.Insert(0, new DockNamedLayout(_defaultName, isDefault: true));
			}
			Current = Find(state?.CurrentName) ?? _all.First(l => l.IsDefault);
			_isAutoSaved = state?.IsAutoSaved ?? true;
			TakeMissingAsSaved();
			HasChanges = FindChanges();
		}

		// -- THE INSIDE --

		// While it is auto-saved, a layout's own copy is written when it stops being the current one, not at every move.
		private void KeepAutoSaved()
		{
			if (_isAutoSaved) Current.Saved = _set.TakeAll();
		}

		private void BringBack()
		{
			_isBusy = true;
			try { _set.Replace(Current.Saved); }
			finally { _isBusy = false; }
			// Placing it among the items it does not cover can cut its shares differently, so what came on screen is what is saved.
			if (_set.CurrentKey.Length > 0) Current.Saved[_set.CurrentKey] = _set.TakeAll()[_set.CurrentKey];
			Finish();
		}

		private void Finish()
		{
			HasChanges = FindChanges();
			Changed?.Invoke(this, EventArgs.Empty);
		}

		private void OnMoved()
		{
			if (_isAutoSaved || _isBusy || _layout.IsArranging || _set.IsApplying) return;
			Refresh();
		}

		private void Refresh()
		{
			var now = FindChanges();
			if (now == HasChanges) return;
			HasChanges = now;
			Changed?.Invoke(this, EventArgs.Empty);
		}

		// An item is gone for good, so no layout has it any more. That alone is no change of the user's: a layout with none stays so.
		private void OnForgetting(string itemId)
		{
			if (!_all.SelectMany(l => l.Saved.Values).Any(s => s.Items.ContainsKey(itemId))) return;
			foreach (var layout in _all) layout.Saved = layout.Saved.ToDictionary(s => s.Key, s => s.Value.Without(itemId), StringComparer.Ordinal);
			if (!HasChanges) Current.Saved = _set.TakeAll();
			Finish();
		}

		private bool FindChanges() =>
			!_isAutoSaved && _set.TakeAll().Any(now => Current.Saved.TryGetValue(now.Key, out var saved) && !DockLayoutCompare.AreSame(now.Value, saved));

		// The old key's arrangement is put away, and the new one's is not on screen yet.
		private void OnSwitched(object? sender, DockLayoutSwitchedEventArgs e)
		{
			if (_isAutoSaved) return;
			if (_set.Remembered.TryGetValue(e.NewKey, out var remembered))
			{
				if (!Current.Saved.TryGetValue(e.NewKey, out var saved)) Current.Saved[e.NewKey] = saved = remembered;
				_isAsSaved = DockLayoutCompare.AreSame(remembered, saved);
				return; // OnApplied goes on
			}
			TakeMissingAsSaved();
			Finish();
		}

		private void OnApplied(object? sender, DockLayoutAppliedEventArgs e)
		{
			if (_isAutoSaved || _isBusy) return;
			if (_isAsSaved && !e.IsReset) Current.Saved[e.Key] = _set.TakeAll()[e.Key];
			_isAsSaved = false;
			Finish();
		}

		// A key the current layout has nothing for: what is there now is what is saved.
		private void TakeMissingAsSaved()
		{
			foreach (var (key, state) in _set.TakeAll()) Current.Saved.TryAdd(key, state);
		}
	}

	/// <summary>One of the user's layouts. Only <see cref="DockNamedLayouts"/> changes it.</summary>
	public sealed class DockNamedLayout
	{
		internal DockNamedLayout(string name, bool isDefault)
		{
			Name = name;
			IsDefault = isDefault;
		}

		/// <summary>The name the user gave it.</summary>
		public string Name { get; internal set; }

		/// <summary>The one that is always there.</summary>
		public bool IsDefault { get; }

		// Every key's arrangement as last saved.
		internal Dictionary<string, DockLayoutState> Saved { get; set; } = new(StringComparer.Ordinal);
	}

	/// <summary><see cref="DockNamedLayouts"/> as plain data an app stores in its own settings.</summary>
	public sealed record DockNamedLayoutsState
	{
		/// <summary>The name of <see cref="DockNamedLayouts.Current"/>.</summary>
		public string? CurrentName { get; init; }

		/// <summary><see cref="DockNamedLayouts.IsAutoSaved"/>.</summary>
		public bool IsAutoSaved { get; init; } = true;

		/// <summary>The layouts, in order.</summary>
		public List<DockNamedLayoutState>? Layouts { get; init; }
	}

	/// <summary>One named layout, saved.</summary>
	public sealed record DockNamedLayoutState
	{
		/// <summary><see cref="DockNamedLayout.Name"/>.</summary>
		public string? Name { get; init; }

		/// <summary><see cref="DockNamedLayout.IsDefault"/>.</summary>
		public bool IsDefault { get; init; }

		/// <summary>The arrangement of each key of the <see cref="DockLayoutSet"/>. While the layout is current and auto-saved this may be
		/// out of date: what is on screen is the truth.</summary>
		public Dictionary<string, DockLayoutState>? Arrangements { get; init; }
	}
}
