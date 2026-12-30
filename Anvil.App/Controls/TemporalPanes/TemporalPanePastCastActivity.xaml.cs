using System.ComponentModel;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Anvil.Models;
using Anvil.ViewModels;
using DragDock.WinUI;

namespace Anvil.Controls.TemporalPanes
{
	/// <summary>
	/// PastCast's Activity section (see the XAML header). Everything it says is <see cref="TemporalActivityViewModel"/>'s; this draws it, as
	/// much as its size takes.
	/// </summary>
	public sealed partial class TemporalPanePastCastActivity : UserControl
	{
		private TemporalActivityViewModel? _activity;
		private readonly DockSlotWatcher _slot;

		public TemporalPanePastCastActivity()
		{
			InitializeComponent();
			_slot = new DockSlotWatcher(this, ShowShape);
			// Follow on Loaded too: the visual states only apply once the control is in the tree, and one that is unloaded and
			// loaded again keeps the same Activity (no property change to follow it again).
			Loaded += (_, _) => FollowActivity(Activity);
			Unloaded += (_, _) => FollowActivity(null);
		}

		/// <summary>PastCast's activity (MapViewModel.PastCastActivity).</summary>
		public TemporalActivityViewModel? Activity
		{
			get => (TemporalActivityViewModel?)GetValue(ActivityProperty);
			set => SetValue(ActivityProperty, value);
		}

		public static readonly DependencyProperty ActivityProperty =
			DependencyProperty.Register(nameof(Activity), typeof(TemporalActivityViewModel), typeof(TemporalPanePastCastActivity),
				new PropertyMetadata(null, (d, e) => ((TemporalPanePastCastActivity)d).FollowActivity(e.NewValue as TemporalActivityViewModel)));

		private void OnRetryClick(object sender, RoutedEventArgs e) => Activity?.RetryFailed();

		// -- x:Bind helpers --

		public Visibility Shown(bool value) => value ? Visibility.Visible : Visibility.Collapsed;

		// With nothing loaded there is nothing for a dot to say.
		public Visibility DotShown(PastLayerState state) => Shown(state != PastLayerState.Waiting);

		public Brush DotBrush(PastLayerState state) => TemporalPaneActivityLoadRow.BrushFor(state);

		// While it loads or after a failure the summary needs the room.
		public Visibility EventShown(PastLayerState state, string day) => Shown(state == PastLayerState.Loaded && !string.IsNullOrEmpty(day));

		// Whole, whatever was cut short or left out.
		public string LineTip(string summary, string title) => string.IsNullOrEmpty(title) ? summary : $"{summary}\n{title}";

		// -- What shows: by its size, and by whether the section has a title row or a grip --

		private void ShowShape()
		{
			var shape = PastCastActivityShapes.For(_slot.Size);
			VisualStateManager.GoToState(this, shape.ToString(), false);
			VisualStateManager.GoToState(this, PastCastActivityShapes.HasEventBeside(shape, ActualWidth) ? "EventBeside" : "EventAway", false);
		}

		private void FollowActivity(TemporalActivityViewModel? activity)
		{
			if (_activity is not null) _activity.PropertyChanged -= OnActivityPropertyChanged;
			_activity = activity;
			if (_activity is not null) _activity.PropertyChanged += OnActivityPropertyChanged;
			ShowLoadState();
		}

		private void OnActivityPropertyChanged(object? sender, PropertyChangedEventArgs e)
		{
			if (e.PropertyName == nameof(TemporalActivityViewModel.LoadState)) ShowLoadState();
		}

		private void ShowLoadState() =>
			VisualStateManager.GoToState(this, _activity is { LoadState: not PastLayerState.Waiting } ? "HasLoad" : "NoLoad", false);
	}
}
