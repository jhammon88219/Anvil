using System;
using Anvil.Models;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.System;
using Windows.UI.Core;
using DispatcherQueueTimer = Microsoft.UI.Dispatching.DispatcherQueueTimer;

namespace Anvil.Controls.Composites
{
	/// <summary>
	/// What a <see cref="MapPopup"/> says, minus its header (see the XAML header): shown by the
	/// Selected Details section. A null <see cref="Popup"/> draws nothing.
	/// </summary>
	public sealed partial class MapPopupDetails : UserControl
	{
		public MapPopupDetails()
		{
			InitializeComponent();
			SizeChanged += (_, e) => MapPopupDetailsScroller.MaxHeight = SelectedDetailsShapes.WholeLines(e.NewSize.Height);
			_settle = DispatcherQueue.CreateTimer();
			_settle.Interval = TimeSpan.FromMilliseconds(150);
			_settle.IsRepeating = false;
			_settle.Tick += (_, _) => Settle();
			Unloaded += (_, _) => _settle.Stop();
		}

		/// <summary>What to say.</summary>
		public MapPopup? Popup
		{
			get => (MapPopup?)GetValue(PopupProperty);
			set => SetValue(PopupProperty, value);
		}

		public static readonly DependencyProperty PopupProperty =
			DependencyProperty.Register(nameof(Popup), typeof(MapPopup), typeof(MapPopupDetails),
				// Another text starts at its top, not where the last one was scrolled to.
				new PropertyMetadata(null, (d, _) => ((MapPopupDetails)d).ScrollToTop()));

		/// <summary>The room left and right of the text.</summary>
		public double SideRoom
		{
			get => (double)GetValue(SideRoomProperty);
			set => SetValue(SideRoomProperty, value);
		}

		public static readonly DependencyProperty SideRoomProperty =
			DependencyProperty.Register(nameof(SideRoom), typeof(double), typeof(MapPopupDetails), new PropertyMetadata(14d));

		public Thickness Sides(double room) => new(room, 0, room, 0);

		public Thickness PastSides(double room) => new(-room, 0, -room, 0);

		public Visibility ShowsDivider(MapPopup? popup) => Shown(popup is { HasFacts: true } && (popup.HasBody || popup.HasSource));

		// A line's room under the body.
		public Thickness SourceMargin(MapPopup? popup) => new(0, popup is { HasBody: true } ? SelectedDetailsShapes.TextLine : 0, 0, 0);

		public Visibility ShowsAction(MapPopup? popup) => Shown(popup is { HasAction: true });

		private static Visibility Shown(bool shown) => shown ? Visibility.Visible : Visibility.Collapsed;

		/// <summary>The action button was pressed; the host runs it.</summary>
		public event EventHandler? ActionClicked;

		private void OnActionClick(object sender, RoutedEventArgs e) => ActionClicked?.Invoke(this, EventArgs.Empty);

		// -- A scroll comes to rest on a whole line --

		private readonly DispatcherQueueTimer _settle; // a moment after the last scroll, so turning the wheel on is never fought
		private int _line;                             // the one on top at rest

		private void ScrollToTop()
		{
			_line = 0;
			MapPopupDetailsScroller.ChangeView(null, 0, null, disableAnimation: true);
		}

		private void OnViewChanged(object? sender, ScrollViewerViewChangedEventArgs e)
		{
			if (!e.IsIntermediate) _settle.Start();
		}

		private void Settle()
		{
			// The scroll thumb is held, or text is being selected: not yet.
			if (InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.LeftButton).HasFlag(CoreVirtualKeyStates.Down)) { _settle.Start(); return; }
			var viewer = MapPopupDetailsScroller;
			_line = WarningCardsLayout.SettledRow(viewer.VerticalOffset, _line, SelectedDetailsShapes.TextLine);
			// The end is the end: an action button there is not a whole number of lines.
			var to = Math.Min(_line * SelectedDetailsShapes.TextLine, viewer.ScrollableHeight);
			if (Math.Abs(to - viewer.VerticalOffset) > 0.5) viewer.ChangeView(null, to, null);
		}
	}
}
