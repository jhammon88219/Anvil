using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.Foundation;
using Anvil.Controls.TemporalPanes.DragMoveLayerExpanders;
using Anvil.ViewModels;

namespace Anvil.Controls.TemporalPanes
{
	/// <summary>
	/// ONE temporal mode's pane (see the XAML header): an overlay in MainWindow's map band, declared there three times -
	/// once per <see cref="TemporalMode"/> - and shown while that mode's pane flag on <see cref="MapViewModel"/> is set.
	/// Its body is built the first time it shows and kept from then on.
	/// </summary>
	public sealed partial class TemporalPane : UserControl
	{
		public TemporalPane()
		{
			InitializeComponent();
			// The body is built on FIRST SHOW (see the XAML header): Visibility is MainWindow's bind to the pane flag.
			RegisterPropertyChangedCallback(VisibilityProperty, (_, _) => RealizeIfShown());
			Loaded += (_, _) => RealizeIfShown();
		}

		/// <summary>Which mode this pane shows: picks the Content (x:Load in the XAML). Set ONCE in MainWindow.xaml.</summary>
		public TemporalMode Mode
		{
			get => (TemporalMode)GetValue(ModeProperty);
			set => SetValue(ModeProperty, value);
		}

		public static readonly DependencyProperty ModeProperty =
			DependencyProperty.Register(nameof(Mode), typeof(TemporalMode), typeof(TemporalPane), new PropertyMetadata(TemporalMode.Now));

		/// <summary>The coordinator view model, handed to whichever Content loads; bound from the host.</summary>
		public MapViewModel ViewModel
		{
			get => (MapViewModel)GetValue(ViewModelProperty);
			set => SetValue(ViewModelProperty, value);
		}

		public static readonly DependencyProperty ViewModelProperty =
			DependencyProperty.Register(nameof(ViewModel), typeof(MapViewModel), typeof(TemporalPane),
				new PropertyMetadata(null, (d, _) => ((TemporalPane)d).ApplyWidth()));

		/// <summary>The body has been built (first show). Never goes back to false.</summary>
		public bool IsRealized { get; private set; }

		/// <summary>The body has loaded after its first show - MapViewModel's LAUNCH WINDOWS shows the next pane on it.</summary>
		public event EventHandler? Shown;

		// The XAML's x:Load switches - exactly one is true.
		public bool IsPast => Mode == TemporalMode.Past;
		public bool IsNow => Mode == TemporalMode.Now;
		public bool IsFore => Mode == TemporalMode.Fore;

		/// <summary>This pane's activity expander (radar + feeds for NowCast; the outlook for Fore; the loads for Past).</summary>
		public TemporalActivityViewModel PaneActivity => ViewModel.ActivityFor(Mode);

		private void RealizeIfShown()
		{
			if (IsRealized || Visibility != Visibility.Visible || !IsLoaded || ViewModel is null) { return; }
			IsRealized = true;
			var started = System.Diagnostics.Stopwatch.GetTimestamp();
			Bindings.Update();
			Anvil.Services.RadarDiagnostics.Log("ui", "pane.build", ("pane", Mode.ToString()), ("pass", "build"),
				("ms", (long)System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds), ("minimized", IsMinimized));
			_bodyMeasured = false;
		}

		// Startup freeze hunt, 2026-12-03: the worst launch freeze ends as the ForeCast pane first draws. Building the body
		// (above) and its FIRST LAYOUT (here) are each logged as "ui pane.build", so a run says which pane costs what.
		private bool _bodyMeasured = true;

		protected override Size MeasureOverride(Size availableSize)
		{
			if (_drag != DragKind.None)
			{
				// Drag smoothness hunt, 2026-12-10: the pane's own re-layout per drag step, summed into "ui pane.resize".
				var t0 = System.Diagnostics.Stopwatch.GetTimestamp();
				var measured = base.MeasureOverride(availableSize);
				_dragMeasureMs += System.Diagnostics.Stopwatch.GetElapsedTime(t0).TotalMilliseconds;
				return measured;
			}
			if (_bodyMeasured) return base.MeasureOverride(availableSize);
			_bodyMeasured = true;
			var started = System.Diagnostics.Stopwatch.GetTimestamp();
			var size = base.MeasureOverride(availableSize);
			Anvil.Services.RadarDiagnostics.Log("ui", "pane.build", ("pane", Mode.ToString()), ("pass", "measure"),
				("ms", (long)System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds), ("minimized", IsMinimized));
			return size;
		}

		// "Shown" once the body's first layout has run: a Low-priority hop lets the frame it is in finish first.
		private void OnBodyLoaded(object sender, RoutedEventArgs e)
		{
			ApplyMinimized();
			DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () => Shown?.Invoke(this, EventArgs.Empty));
		}

		// ===== MINIMIZED (see the XAML header) =====

		/// <summary>The pane is minimized to its key column. Bound from MainWindow (MapViewModel.Is*PaneMinimized).</summary>
		public bool IsMinimized
		{
			get => (bool)GetValue(IsMinimizedProperty);
			set => SetValue(IsMinimizedProperty, value);
		}
		public static readonly DependencyProperty IsMinimizedProperty =
			DependencyProperty.Register(nameof(IsMinimized), typeof(bool), typeof(TemporalPane),
				new PropertyMetadata(false, (d, _) => ((TemporalPane)d).OnMinimizedChanged()));

		/// <summary>A minimized pane's width: a 32 px key + 4 px each side.</summary>
		private const double MinimizedWidth = 40;
		private const int PlaceAttempts = 5;          // layout passes a starting-minimized body gets to be measured

		private IReadOnlyList<TemporalPaneKeyColumnItem> _keys = Array.Empty<TemporalPaneKeyColumnItem>();

		private DragMoveLayerExpanderHost? ActiveHost => Mode switch
		{
			TemporalMode.Past => TemporalPanePastCastContent?.LayerHost,
			TemporalMode.Now => TemporalPaneNowCastContent?.LayerHost,
			_ => TemporalPaneForeCastContent?.LayerHost,
		};

		// The pane's OWN width is the one thing MainWindow's layout reads (strip ends, rail, headers, map frame).
		private void OnMinimizedChanged()
		{
			ApplyWidth();
			ApplyMinimized();
		}

		// ===== WIDTH + THE DRAG EDGE (2026-12-10; see the XAML's TemporalPaneResizeGrip) =====

		/// <summary>The narrowest full pane: Styles.xaml TemporalPaneWidth, sized from the layer rows' columns.</summary>
		private static double MinFullWidth => (double)Application.Current.Resources["TemporalPaneWidth"];

		/// <summary>How far past the key column a drag must go before releasing opens the pane.</summary>
		private const double OpenSlop = 8;

		private double _fullWidth = double.NaN; // the full pane's width: the saved one, else the minimum
		private bool _savedWidthRead;

		/// <summary>The full pane's width. The saved width is read once, the first time the view model is there.</summary>
		private double FullWidth
		{
			get
			{
				if (!_savedWidthRead && ViewModel is { } vm)
				{
					_savedWidthRead = true;
					var saved = vm.PaneWidth(Mode);
					if (saved >= MinFullWidth) { _fullWidth = saved; }
				}
				if (double.IsNaN(_fullWidth)) { _fullWidth = MinFullWidth; }
				return _fullWidth;
			}
		}

		/// <summary>The body's width (the XAML binds it): always the FULL width, minimized or not.</summary>
		public double BodyWidth
		{
			get => (double)GetValue(BodyWidthProperty);
			set => SetValue(BodyWidthProperty, value);
		}
		public static readonly DependencyProperty BodyWidthProperty =
			DependencyProperty.Register(nameof(BodyWidth), typeof(double), typeof(TemporalPane), new PropertyMetadata(double.NaN));

		/// <summary>The drag label's words: the width while resizing, else what releasing will do.</summary>
		public string ResizeLabel
		{
			get => (string)GetValue(ResizeLabelProperty);
			set => SetValue(ResizeLabelProperty, value);
		}
		public static readonly DependencyProperty ResizeLabelProperty =
			DependencyProperty.Register(nameof(ResizeLabel), typeof(string), typeof(TemporalPane), new PropertyMetadata(""));

		private void ApplyWidth()
		{
			var full = FullWidth;
			BodyWidth = full;
			Width = IsMinimized ? MinimizedWidth : full;
		}

		private void SetFullWidth(double width)
		{
			_fullWidth = Math.Round(width);
			ApplyWidth();
		}

		// The edge stands on the MAP side: the right edge for the left panes, the left edge for ForeCast.
		public HorizontalAlignment GripAlignment(bool rightPane) => rightPane ? HorizontalAlignment.Left : HorizontalAlignment.Right;
		public Thickness GripMargin(bool rightPane) => rightPane ? new Thickness(-4, 0, 0, 0) : new Thickness(0, 0, -4, 0);
		public string GripToolTip(bool minimized) => minimized
			? "Drag out to open the pane."
			: "Drag to resize. Drag narrower to minimize.";

		private enum DragKind { None, Resize, Open }
		private enum DropAction { None, Minimize, Open }

		private DragKind _drag;
		private DropAction _drop;
		private double _widthAtPress;  // the full width when the drag began: a pane minimized by dragging reopens at it
		private double _grabOffset;    // the pane's width minus the pointer's distance from the window edge, at the press
		private double _openWidth;     // what a ReleaseToOpen drop opens the pane to

		/// <summary>The pointer's distance from this pane's WINDOW edge (left for Past/Now, right for ForeCast).</summary>
		private double EdgeDistance(PointerRoutedEventArgs e)
		{
			var layer = Parent as FrameworkElement ?? this;
			var x = e.GetCurrentPoint(layer).Position.X;
			return IsFore ? layer.ActualWidth - x : x;
		}

		private void GoToResizeState(string state) => VisualStateManager.GoToState(this, state, false);

		private void OnGripEntered(object sender, PointerRoutedEventArgs e)
		{
			if (_drag == DragKind.None) { GoToResizeState("Hover"); }
		}

		private void OnGripExited(object sender, PointerRoutedEventArgs e)
		{
			if (_drag == DragKind.None) { GoToResizeState("Idle"); }
		}

		private void OnGripPressed(object sender, PointerRoutedEventArgs e)
		{
			if (ViewModel is null || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) { return; }
			if (sender is not UIElement grip || !grip.CapturePointer(e.Pointer)) { return; }
			_drag = IsMinimized ? DragKind.Open : DragKind.Resize;
			_drop = DropAction.None;
			_widthAtPress = FullWidth;
			_grabOffset = Width - EdgeDistance(e);
			RaiseShield();
			StartDragTimings();
			e.Handled = true;
		}

		// ----- Drag smoothness hunt (2026-12-10, temporary): one "ui pane.resize" log line per drag says how many frames
		// drew, the worst gap between them, and how much of the time went to this pane's re-layout. MainWindow logs its
		// own share per step ("ui pane.dock"). Remove once the drag is smooth. -----
		private int _dragMoves;
		private int _dragFrames;
		private long _dragStartTicks;
		private long _lastFrameTicks;
		private double _dragMaxGapMs;
		private double _dragMeasureMs;

		private void StartDragTimings()
		{
			_dragMoves = 0;
			_dragFrames = 0;
			_dragMaxGapMs = 0;
			_dragMeasureMs = 0;
			_lastFrameTicks = 0;
			_dragStartTicks = System.Diagnostics.Stopwatch.GetTimestamp();
			Microsoft.UI.Xaml.Media.CompositionTarget.Rendering += OnDragFrame;
		}

		private void OnDragFrame(object? sender, object e)
		{
			var now = System.Diagnostics.Stopwatch.GetTimestamp();
			if (_lastFrameTicks != 0)
			{
				var gap = System.Diagnostics.Stopwatch.GetElapsedTime(_lastFrameTicks, now).TotalMilliseconds;
				if (gap > _dragMaxGapMs) { _dragMaxGapMs = gap; }
			}
			_lastFrameTicks = now;
			_dragFrames++;
		}

		private void EndDragTimings()
		{
			Microsoft.UI.Xaml.Media.CompositionTarget.Rendering -= OnDragFrame;
			var totalMs = System.Diagnostics.Stopwatch.GetElapsedTime(_dragStartTicks).TotalMilliseconds;
			Anvil.Services.RadarDiagnostics.Log("ui", "pane.resize", ("pane", Mode.ToString()),
				("ms", (long)totalMs), ("moves", _dragMoves), ("frames", _dragFrames),
				("fps", totalMs > 0 ? Math.Round(_dragFrames * 1000.0 / totalMs, 1) : 0),
				("worstGapMs", Math.Round(_dragMaxGapMs, 1)), ("paneLayoutMs", Math.Round(_dragMeasureMs, 1)));
		}

		private void OnGripMoved(object sender, PointerRoutedEventArgs e)
		{
			if (_drag == DragKind.None) { return; }
			_dragMoves++;
			var wanted = EdgeDistance(e) + _grabOffset;

			if (_drag == DragKind.Resize)
			{
				if (wanted < MinFullWidth)
				{
					// Past the minimum: the pane stops at it and dims; the outline is the key column it will become.
					SetFullWidth(MinFullWidth);
					_drop = DropAction.Minimize;
					ResizeLabel = "Release to minimize";
					PlaceOutline(MinimizedWidth);
					GoToResizeState("ReleaseToMinimize");
				}
				else
				{
					SetFullWidth(wanted);
					_drop = DropAction.None;
					ResizeLabel = $"{_fullWidth:0} px";
					GoToResizeState("Resizing");
				}
			}
			else if (wanted <= MinimizedWidth + OpenSlop)
			{
				// Still on the key column: nothing to open yet.
				_drop = DropAction.None;
				GoToResizeState("Hover");
			}
			else
			{
				// Out over the map: the outline is the pane it will open to, at least the width it had before.
				_openWidth = Math.Round(Math.Max(_widthAtPress, wanted));
				_drop = DropAction.Open;
				ResizeLabel = "Release to open";
				PlaceOutline(_openWidth);
				GoToResizeState("ReleaseToOpen");
			}
			PlaceLabel(e);
			e.Handled = true;
		}

		private void OnGripReleased(object sender, PointerRoutedEventArgs e)
		{
			if (_drag == DragKind.None) { return; }
			var drop = _drop;
			EndDrag();
			(sender as UIElement)?.ReleasePointerCapture(e.Pointer);

			switch (drop)
			{
				case DropAction.Minimize:
					// Reopens at the width it had before this drag, not at the minimum it was squeezed to.
					SetFullWidth(_widthAtPress);
					ViewModel?.SetPaneWidth(Mode, _fullWidth);
					ViewModel?.SetPaneMinimized(Mode, true);
					break;
				case DropAction.Open:
					SetFullWidth(_openWidth);
					ViewModel?.SetPaneWidth(Mode, _fullWidth);
					ViewModel?.SetPaneMinimized(Mode, false);
					break;
				default:
					ViewModel?.SetPaneWidth(Mode, _fullWidth);
					break;
			}
			e.Handled = true;
		}

		// Capture taken away mid-drag (another window, a lost pointer): keep the width reached, minimize or open nothing.
		private void OnGripCaptureLost(object sender, PointerRoutedEventArgs e)
		{
			if (_drag == DragKind.None) { return; }
			var resized = _drag == DragKind.Resize;
			EndDrag();
			if (resized) { ViewModel?.SetPaneWidth(Mode, _fullWidth); }
		}

		private void EndDrag()
		{
			EndDragTimings();
			_drag = DragKind.None;
			_drop = DropAction.None;
			GoToResizeState("Idle");
			VisualStateManager.GoToState(this, "NotDragging", false);
		}

		// The drag cover's size comes from the pane LAYER (the window's map band), which XAML here can't see: twice the
		// layer's width, starting one layer-width to the left, covers the layer wherever this pane sits and however wide
		// it grows. The element is declared in the XAML (TemporalPaneResizeShield).
		private void RaiseShield()
		{
			var layer = Parent as FrameworkElement ?? this;
			TemporalPaneResizeShield.Width = layer.ActualWidth * 2;
			TemporalPaneResizeShield.Height = layer.ActualHeight;
			Canvas.SetLeft(TemporalPaneResizeShield, -layer.ActualWidth);
			VisualStateManager.GoToState(this, "Dragging", false);
		}

		// The outline and label follow the pointer, so their spot is computed here (geometry XAML can't express); both
		// elements are declared in the XAML's TemporalPaneResizePreview.
		private void PlaceOutline(double width)
		{
			TemporalPaneResizeOutline.Width = width;
			TemporalPaneResizeOutline.Height = ActualHeight;
			// Measured from the window edge: a ForeCast outline grows leftward from the pane's right edge.
			Canvas.SetLeft(TemporalPaneResizeOutline, IsFore ? Width - width : 0);
		}

		private void PlaceLabel(PointerRoutedEventArgs e)
		{
			var at = e.GetCurrentPoint(this).Position;
			var labelWidth = TemporalPaneResizeLabel.ActualWidth;
			Canvas.SetLeft(TemporalPaneResizeLabel, IsFore ? at.X - labelWidth - 16 : at.X + 16);
			Canvas.SetTop(TemporalPaneResizeLabel, at.Y + 20);
		}

		private void ApplyMinimized()
		{
			if (TemporalPaneBody is null)
			{
				// Not built yet: OnBodyLoaded applies it. Until then there is nothing to show either way.
				TemporalPaneKeyColumn.Visibility = Visibility.Collapsed;
				return;
			}

			if (!IsMinimized)
			{
				TemporalPaneBody.Visibility = Visibility.Visible;
				TemporalPaneBody.Opacity = 1;
				TemporalPaneBody.IsHitTestVisible = true;
				TemporalPaneKeyColumn.Visibility = Visibility.Collapsed;
				SetKeys(Array.Empty<TemporalPaneKeyColumnItem>());
				return;
			}

			// Invisible but still LAID OUT (full width) until the keys are placed from it; then out of the way entirely.
			TemporalPaneBody.Opacity = 0;
			TemporalPaneBody.IsHitTestVisible = false;
			TemporalPaneKeyColumn.Visibility = Visibility.Visible;
			PlaceKeysThenCollapse(PlaceAttempts);
		}

		private void PlaceKeysThenCollapse(int attemptsLeft)
		{
			if (!IsMinimized || TemporalPaneBody is null) { return; }
			if (PlaceKeys())
			{
				TemporalPaneBody.Visibility = Visibility.Collapsed;
				return;
			}
			// Not laid out yet (a pane that STARTS minimized): try again after the next layout pass.
			if (attemptsLeft > 0)
			{
				DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () => PlaceKeysThenCollapse(attemptsLeft - 1));
			}
		}

		/// <summary>Fill the key column from the layer list and place it on the full pane's rows. False = the body has
		/// no layout to read yet.</summary>
		private bool PlaceKeys()
		{
			if (ActiveHost is not { } host || host.UnscrolledTop(this) is not double keysTop) { return false; }
			TemporalPaneKeyColumn.KeysTop = keysTop;
			SetKeys(host.KeyLayers.Select(layer => new TemporalPaneKeyColumnItem(layer)).ToList());
			return true;
		}

		private void SetKeys(IReadOnlyList<TemporalPaneKeyColumnItem> keys)
		{
			foreach (var old in _keys) { old.Dispose(); }
			_keys = keys;
			TemporalPaneKeyColumn.Items = keys;
		}
	}
}
