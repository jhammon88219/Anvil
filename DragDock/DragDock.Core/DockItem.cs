using System;
using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace DragDock
{
	/// <summary>
	/// One part of an app's UI that can be docked in the app's window, floated in its own window, or hidden.
	/// </summary>
	/// <remarks>
	/// <para>
	/// An item is DATA, never a UI element. Wherever it shows (docked, or in a floating window), the WinUI side builds a
	/// fresh view from <see cref="ViewModel"/> through the app's DataTemplate. WinUI cannot move one live element between
	/// windows safely, so DragDock never tries.
	/// </para>
	/// <para>
	/// Items are made by <see cref="DockLayout.Add"/>, which also restores any saved state for the item's id.
	/// </para>
	/// <para>
	/// Every property raises PropertyChanged, so an app can bind straight to an item, for example a View menu toggle
	/// bound two-way to <see cref="IsVisible"/>.
	/// </para>
	/// </remarks>
	public sealed class DockItem : INotifyPropertyChanged
	{
		private DockItemState _state = DockItemState.Docked;
		private DockItemState _shownState = DockItemState.Docked;
		private DockItemBounds? _floatingBounds;
		private bool _isAvailable = true;
		private bool _isEnabled = true;
		private string _title;
		private string _group;

		internal DockItem(DockLayout layout, string id, string title, object? viewModel, string group, string view)
		{
			Layout = layout;
			Id = id;
			_title = title;
			_group = group;
			ViewModel = viewModel;
			View = view;
		}

		/// <summary>The layout it is part of.</summary>
		public DockLayout Layout { get; }

		/// <summary>The stable id this item is saved under. Never change it once users have saved layouts.</summary>
		public string Id { get; }

		/// <summary>
		/// The name shown on the item's header, its tab and its floating window's title bar. The app may change it at any time: a document
		/// saved under a name, another language. Never saved, and an item is found by its <see cref="Id"/>, so a new title moves nothing.
		/// </summary>
		/// <exception cref="ArgumentException">It is empty.</exception>
		public string Title
		{
			get => _title;
			set
			{
				if (string.IsNullOrWhiteSpace(value)) throw new ArgumentException("A dock item needs a title.", nameof(value));
				if (_title == value) return;
				_title = value;
				OnPropertyChanged();
			}
		}

		/// <summary>
		/// The part of the app the item belongs to, shown before the title so a moved item still says where it is from.
		/// Empty = none. Display only: never saved. The app may change it at any time, for an item that several parts share.
		/// </summary>
		public string Group
		{
			get => _group;
			set
			{
				if (_group == (value ??= "")) return;
				_group = value;
				OnPropertyChanged();
			}
		}

		/// <summary>What the app's DataTemplate is applied to, docked and in a floating window alike.</summary>
		public object? ViewModel { get; }

		/// <summary>Which of the app's views it shows: the name after <c>DockItem</c> in the DataTemplate's. The <see cref="Id"/>, unless
		/// <see cref="DockLayout.Add"/> was given another, which is how several items share one. Never saved.</summary>
		public string View { get; }

		/// <summary>The sizes this item snaps to while a line beside it is dragged, instead of <see cref="DockLayout.Snaps"/>. Null = the
		/// layout's. Never saved.</summary>
		public DockSnaps? Snaps { get; set; }

		/// <summary>Lets the item get as thin as a toolbar, with a grip in place of its title row (<see cref="DockCompact"/>). Null, the
		/// default = it always has a title. Set it when the item is added. Never saved.</summary>
		public DockCompact? Compact { get; set; }

		/// <summary>The smallest this item gets, instead of what the app gives every section. With one it also never shuts to its title row.
		/// Null, the default = none of its own. Set it when the item is added. Never saved.</summary>
		public DockLeast? Least { get; set; }

		/// <summary>False = it only docks: <see cref="Float"/> does nothing (<see cref="DockLayout.BackgroundItem"/>).</summary>
		public bool CanFloat { get; internal init; } = true;

		/// <summary>True if it stands for the app's own background (<see cref="DockLayout.BackgroundItem"/>).</summary>
		public bool IsBackground => ReferenceEquals(Layout.BackgroundItem, this);

		/// <summary>True if it is docked in the center while the app's background shows there, so it is out of sight until the background is
		/// a section again (<see cref="DockTree.IsWaiting"/>).</summary>
		public bool IsWaiting => IsDocked && Layout.Tree.IsWaiting(Id);

		private bool _wasWaiting;

		internal void RefreshWaiting()
		{
			if (_wasWaiting == IsWaiting) return;
			_wasWaiting = !_wasWaiting;
			OnPropertyChanged(nameof(IsWaiting));
			OnPropertyChanged(nameof(IsVisible));
		}

		/// <summary>Where the item is right now.</summary>
		public DockItemState State
		{
			get => _state;
			private set
			{
				if (_state == value) return;
				_state = value;
				OnPropertyChanged();
				OnPropertyChanged(nameof(IsDocked));
				OnPropertyChanged(nameof(IsFloating));
				OnPropertyChanged(nameof(IsVisible));
				StateChanged?.Invoke(this, EventArgs.Empty);
			}
		}

		/// <summary>
		/// Where the item goes when it is shown: Docked or Floating, never Hidden. While the item is visible this equals
		/// <see cref="State"/>; while it is hidden it remembers where it was, so <see cref="Show"/> can put it back there.
		/// </summary>
		public DockItemState ShownState
		{
			get => _shownState;
			private set
			{
				if (_shownState == value) return;
				_shownState = value;
				OnPropertyChanged();
			}
		}

		/// <summary>True while the item sits in its place in the <see cref="DockLayout.Tree"/>.</summary>
		public bool IsDocked => _state == DockItemState.Docked;

		/// <summary>True while the item is in a floating window, alone or as a tab (<see cref="DockLayout.Floats"/>).</summary>
		public bool IsFloating => _state == DockItemState.Floating;

		/// <summary>
		/// False while the item is hidden, or waits (<see cref="IsWaiting"/>). Setting it calls <see cref="Show"/> or <see cref="Hide"/>,
		/// which is what lets a menu toggle bind two-way to it.
		/// </summary>
		public bool IsVisible
		{
			get => _state != DockItemState.Hidden && !IsWaiting;
			set
			{
				if (value == IsVisible) return; // a toggle hears of a change and says it back, and one that waits must not be hidden by that
				if (value) Show();
				else Hide();
			}
		}

		/// <summary>
		/// The floating window's last frame, or null if the item has never floated (the WinUI side then picks a default
		/// spot). Kept while the item is docked or hidden, so it floats again where it was.
		/// </summary>
		public DockItemBounds? FloatingBounds
		{
			get => _floatingBounds;
			set
			{
				if (_floatingBounds == value) return;
				_floatingBounds = value;
				OnPropertyChanged();
				FloatingBoundsChanged?.Invoke(this, EventArgs.Empty);
			}
		}

		/// <summary>
		/// False while the app has no use for the item right now (its feature is switched off). An unavailable floating
		/// item's window goes away, and shows again when the item is available; its state does not change and is not saved, so
		/// it is still floating. Docked, it takes no room for as long, and its
		/// place waits for it. True by default; never saved (the app sets it from its own state at start-up).
		/// </summary>
		public bool IsAvailable
		{
			get => _isAvailable;
			set
			{
				if (_isAvailable == value) return;
				_isAvailable = value;
				OnPropertyChanged();
				AvailabilityChanged?.Invoke(this, EventArgs.Empty);
			}
		}

		/// <summary>Raised when <see cref="IsAvailable"/> changes. Not a layout change: nothing to save.</summary>
		public event EventHandler? AvailabilityChanged;

		/// <summary>
		/// False while the app has paused the item's feature but wants the item to keep its place: its content dims and takes
		/// no input, docked and in a floating window alike, while its title row still works. True by default; never saved.
		/// </summary>
		public bool IsEnabled
		{
			get => _isEnabled;
			set
			{
				if (_isEnabled == value) return;
				_isEnabled = value;
				OnPropertyChanged();
			}
		}

		// -- STYLES: a view that looks different at each size, and the look the user wants to keep --

		/// <summary>The style its view has now, as the view last said (<see cref="StyleFor"/>). Null = its view has no styles, or has not been
		/// shown yet. Never saved.</summary>
		public string? Style
		{
			get => _style;
			private set
			{
				if (_style == value) return;
				_style = value;
				OnPropertyChanged();
				OnPropertyChanged(nameof(HasStyles));
				OnPropertyChanged(nameof(IsStyleFrozen));
			}
		}

		private string? _style;

		/// <summary>The user can freeze its style: its view has more than one.</summary>
		public bool HasStyles => _style is not null;

		/// <summary>The style to keep at every size. Null = the view picks one by its size. Saved with the layout.</summary>
		public string? FrozenStyle
		{
			get => _frozenStyle;
			private set
			{
				if (_frozenStyle == value) return;
				_frozenStyle = value;
				OnPropertyChanged();
				OnPropertyChanged(nameof(IsStyleFrozen));
				FrozenStyleChanged?.Invoke(this, EventArgs.Empty);
			}
		}

		private string? _frozenStyle;

		/// <summary>True while it keeps one style. Setting it to true keeps the one it has now, and does nothing without one. A frozen style
		/// its view does not have (any more) does not count.</summary>
		public bool IsStyleFrozen
		{
			get => _frozenStyle is not null && _frozenStyle == _style;
			set
			{
				if (value && _style is null) return;
				FrozenStyle = value ? _style : null;
			}
		}

		/// <summary>Raised when <see cref="FrozenStyle"/> changes.</summary>
		public event EventHandler? FrozenStyleChanged;

		/// <summary>For a view with more than one style: gives the one to show, which is the frozen one if there is one. Calling it is also
		/// what tells DragDock that the view has styles. The view then fits that style to the room it has.</summary>
		/// <typeparam name="T">The view's styles. Their names are saved, so renaming one forgets that it was frozen.</typeparam>
		/// <param name="bySize">The style the view would pick by its size.</param>
		/// <param name="isOnScreen">False for a copy of the view that is not on screen, such as one made ahead in a floating window. It gets its
		/// style too, but the one on screen says which the section has.</param>
		public T StyleFor<T>(T bySize, bool isOnScreen = true) where T : struct, Enum
		{
			// The name must match too: TryParse also takes a number.
			var style = Enum.TryParse<T>(_frozenStyle, out var frozen) && frozen.ToString() == _frozenStyle ? frozen : bySize;
			if (isOnScreen) Style = style.ToString();
			return style;
		}

		/// <summary>Raised when <see cref="State"/> changes.</summary>
		public event EventHandler? StateChanged;

		/// <summary>Raised when <see cref="FloatingBounds"/> changes.</summary>
		public event EventHandler? FloatingBoundsChanged;

		/// <inheritdoc/>
		public event PropertyChangedEventHandler? PropertyChanged;

		/// <summary>Puts the item in its own floating window, from docked or hidden. For several together, or out of the tabs of a
		/// floating window, see <see cref="DockLayout.Float"/>.</summary>
		public void Float()
		{
			if (CanFloat) MoveTo(DockItemState.Floating);
		}

		/// <summary>Puts the item back in the place it last had, from floating or hidden.</summary>
		public void Dock() => MoveTo(DockItemState.Docked);

		/// <summary>Hides the item, remembering where it was. Does nothing if it is already hidden.</summary>
		public void Hide() => State = DockItemState.Hidden;

		/// <summary>Shows a hidden item where it was before it was hidden. If that is out of sight (<see cref="IsWaiting"/>), it floats, and
		/// keeps its place. Does nothing if it is already visible.</summary>
		public void Show()
		{
			if (_state == DockItemState.Hidden) State = _shownState;
			if (IsWaiting) Float();
			else if (IsBackground) Layout.BringToFront(this); // the user asked for it as a section, so not behind another's tab
		}

		/// <summary>Restores a saved state. Used by <see cref="DockLayout"/> only; raises the same events as a user change.</summary>
		internal void Restore(DockLayoutItemState saved)
		{
			var shown = CanFloat ? saved.ShownState : DockItemState.Docked;
			var state = saved.State == DockItemState.Hidden ? DockItemState.Hidden : shown;
			FrozenStyle = string.IsNullOrWhiteSpace(saved.FrozenStyle) ? null : saved.FrozenStyle; // first, so a view that opens has it
			ShownState = shown;
			// The frame goes in while the item is NOT floating where it can: a window about to close must not jump first, and one
			// about to open must open there.
			if (state != DockItemState.Floating) State = state;
			FloatingBounds = saved.FloatingBounds;
			State = state;
		}

		/// <summary>The item's state in the form an app saves.</summary>
		internal DockLayoutItemState ToSaved() => new(_state, _shownState, _floatingBounds) { FrozenStyle = _frozenStyle };

		private void MoveTo(DockItemState shown)
		{
			ShownState = shown;
			State = shown;
		}

		private void OnPropertyChanged([CallerMemberName] string? name = null) =>
			PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
	}
}
