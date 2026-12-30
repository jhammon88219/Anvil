using System;
using System.Collections.Generic;
using System.Linq;

namespace DragDock
{
	/// <summary>
	/// Several remembered arrangements of one <see cref="DockLayout"/>, each under a key the app picks. One is current: what is on
	/// screen. <see cref="Switch"/> puts it away and brings another back.
	/// </summary>
	/// <remarks>
	/// <para>
	/// A KEY MEANS NOTHING HERE. The app decides what its keys stand for, when to switch, and which items each one covers. A
	/// remembered layout holds only the items its key covers, so bringing one back leaves every other item as it is.
	/// </para>
	/// <para>
	/// THE FIRST SWITCH to a key finds nothing remembered, so it starts from what is on screen.
	/// </para>
	/// <para>
	/// THINGS OF THE APP'S OWN that belong to a layout (a height, say) go along through the events: put them away in
	/// <see cref="Switched"/>, bring them back in <see cref="Applying"/>.
	/// </para>
	/// <para>
	/// SAVING: store <see cref="CurrentKey"/> and <see cref="Remembered"/> in <see cref="Switched"/>, and hand them to
	/// <see cref="Load"/> at the next start. The current layout's live state is <see cref="DockLayout.Save"/>'s, saved at
	/// <see cref="DockLayout.SaveNeeded"/>, so its entry in <see cref="Remembered"/> may be out of date until the next switch. An app that forgets items
	/// (<see cref="DockLayout.Remove"/>) stores <see cref="Remembered"/> then too: they are gone from it.
	/// </para>
	/// </remarks>
	public sealed class DockLayoutSet
	{
		private readonly DockLayout _layout;
		private readonly Func<string, IEnumerable<string>> _itemIdsOf;
		private readonly Dictionary<string, DockLayoutState> _remembered = new(StringComparer.Ordinal);

		/// <summary>Makes a set with nothing remembered and no current key.</summary>
		/// <param name="layout">The layout whose items are arranged.</param>
		/// <param name="itemIdsOf">The ids of the items a key covers.</param>
		public DockLayoutSet(DockLayout layout, Func<string, IEnumerable<string>> itemIdsOf)
		{
			_layout = layout ?? throw new ArgumentNullException(nameof(layout));
			_itemIdsOf = itemIdsOf ?? throw new ArgumentNullException(nameof(itemIdsOf));
			_layout.Forgetting += id =>
			{
				foreach (var (key, state) in _remembered.ToList()) _remembered[key] = state.Without(id);
			};
		}

		/// <summary>Whose layout is on screen. Empty until the first <see cref="Switch"/>, unless <see cref="Load"/> gave one.</summary>
		public string CurrentKey { get; private set; } = "";

		/// <summary>The remembered layouts, by key.</summary>
		public IReadOnlyDictionary<string, DockLayoutState> Remembered => _remembered;

		/// <summary>True while a layout is being applied: several items move at once, so an app that works something out from where
		/// they are can wait for <see cref="Applied"/>.</summary>
		public bool IsApplying { get; private set; }

		/// <summary>The current key changed. Raised after the old layout was put away and before the new one is applied, so
		/// everything on screen is still the old one's.</summary>
		public event EventHandler<DockLayoutSwitchedEventArgs>? Switched;

		/// <summary>The items have moved, and the app now applies its own part of the layout. <see cref="IsApplying"/> is true.</summary>
		public event EventHandler<DockLayoutAppliedEventArgs>? Applying;

		/// <summary>A layout was brought back or reset, and all of it is in place.</summary>
		public event EventHandler<DockLayoutAppliedEventArgs>? Applied;

		/// <summary>Takes saved data in, replacing what was remembered. Moves nothing and raises nothing: the current layout itself
		/// comes back through <see cref="DockLayout.Load"/>.</summary>
		public void Load(string? currentKey, IEnumerable<KeyValuePair<string, DockLayoutState>>? remembered)
		{
			CurrentKey = currentKey ?? "";
			_remembered.Clear();
			if (remembered is null) return;
			foreach (var (key, state) in remembered)
			{
				if (!string.IsNullOrEmpty(key) && state is not null) _remembered[key] = state;
			}
		}

		/// <summary>Puts the current layout away under its key and makes this key current, bringing its own layout back if there is
		/// one. Does nothing if the key is already current.</summary>
		/// <exception cref="ArgumentException">The key is empty.</exception>
		public void Switch(string key)
		{
			if (string.IsNullOrEmpty(key)) throw new ArgumentException("A layout needs a key.", nameof(key));
			if (key == CurrentKey) return;

			var left = CurrentKey;
			if (left.Length > 0) _remembered[left] = Take(left);
			CurrentKey = key;
			Switched?.Invoke(this, new DockLayoutSwitchedEventArgs(left, key));
			if (_remembered.TryGetValue(key, out var state)) Apply(key, state, isReset: false);
		}

		/// <summary>Docks every item the current key covers in its home slot, and where <see cref="DockTree.SetDefault"/> had it. The app's
		/// background stays what it is, a section or the background (<see cref="DockLayout.BackgroundItem"/>). The other keys' layouts are
		/// left alone. Does nothing while no key is current.</summary>
		public void Reset()
		{
			if (CurrentKey.Length == 0) return;
			var ids = _itemIdsOf(CurrentKey).ToHashSet(StringComparer.Ordinal);
			var docked = new DockLayoutItemState(DockItemState.Docked, DockItemState.Docked, null);
			Apply(CurrentKey, new DockLayoutState(DockLayoutState.CurrentVersion,
				ids.ToDictionary(id => id, id => _layout.BackgroundItem is { } b && b.Id == id ? b.ToSaved() : docked)) { Tree = _layout.Tree.DefaultOnly(ids.Contains) }, isReset: true);
		}

		/// <summary>Every key's arrangement as it is now: the remembered ones, and what is on screen for the current one.</summary>
		public Dictionary<string, DockLayoutState> TakeAll()
		{
			var all = new Dictionary<string, DockLayoutState>(_remembered, StringComparer.Ordinal);
			if (CurrentKey.Length > 0) all[CurrentKey] = Take(CurrentKey);
			return all;
		}

		/// <summary>Puts other arrangements in the place of all the remembered ones, and the current key's on screen. If there is none for
		/// it, what is on screen stays, as on a first <see cref="Switch"/>.</summary>
		public void Replace(IEnumerable<KeyValuePair<string, DockLayoutState>> arrangements)
		{
			var all = arrangements.ToList();
			_remembered.Clear();
			foreach (var (key, state) in all) _remembered[key] = state;
			if (_remembered.TryGetValue(CurrentKey, out var current)) Apply(CurrentKey, current, isReset: false);
		}

		private DockLayoutState Take(string key)
		{
			var ids = _itemIdsOf(key).ToHashSet(StringComparer.Ordinal);
			var all = _layout.Save();
			return new DockLayoutState(all.Version, all.Items.Where(i => ids.Contains(i.Key)).ToDictionary(i => i.Key, i => i.Value))
			{
				Tree = all.Tree?.Only(ids.Contains),
				Floats = _layout.Floats.Save(ids.Contains),
			};
		}

		private void Apply(string key, DockLayoutState state, bool isReset)
		{
			var e = new DockLayoutAppliedEventArgs(key, isReset);
			IsApplying = true;
			try
			{
				_layout.Load(state);
				Applying?.Invoke(this, e);
			}
			finally { IsApplying = false; }
			Applied?.Invoke(this, e);
		}
	}

	/// <summary>Which layout was left and which is current now.</summary>
	public sealed class DockLayoutSwitchedEventArgs(string oldKey, string newKey) : EventArgs
	{
		/// <summary>The key that was current. Empty the first time.</summary>
		public string OldKey { get; } = oldKey;

		/// <summary>The key that is current now.</summary>
		public string NewKey { get; } = newKey;
	}

	/// <summary>Which layout was applied, and why.</summary>
	public sealed class DockLayoutAppliedEventArgs(string key, bool isReset) : EventArgs
	{
		/// <summary>The layout's key.</summary>
		public string Key { get; } = key;

		/// <summary>True = it was reset, so the app's own part goes back to normal. False = it was brought back.</summary>
		public bool IsReset { get; } = isReset;
	}
}
