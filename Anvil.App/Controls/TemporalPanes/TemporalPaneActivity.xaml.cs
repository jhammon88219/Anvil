using System.ComponentModel;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Anvil.ViewModels;

namespace Anvil.Controls.TemporalPanes
{
	/// <summary>
	/// ForeCast's or PastCast's Activity section (see the XAML header). Everything it says is <see cref="TemporalActivityViewModel"/>'s;
	/// this draws it, and picks one line or the table by its own height.
	/// </summary>
	public sealed partial class TemporalPaneActivity : UserControl
	{
		// From this height on, the table: its first rows are in view and the rest scrolls. Below it, one line.
		private const double FullFrom = 130;

		private TemporalActivityViewModel? _activity;

		public TemporalPaneActivity()
		{
			InitializeComponent();
			// Follow on Loaded too: the visual states only apply once the control is in the tree, and one that is unloaded and
			// loaded again keeps the same Activity (no property change to follow it again).
			Loaded += (_, _) => Follow(Activity);
			Unloaded += (_, _) => Follow(null);
			// The card is stretched to the section, so what it shows never changes its height and this cannot loop.
			SizeChanged += (_, e) => IsFull = e.NewSize.Height >= FullFrom;
		}

		/// <summary>This mode's activity (MapViewModel.ActivityFor(mode)).</summary>
		public TemporalActivityViewModel? Activity
		{
			get => (TemporalActivityViewModel?)GetValue(ActivityProperty);
			set => SetValue(ActivityProperty, value);
		}

		public static readonly DependencyProperty ActivityProperty =
			DependencyProperty.Register(nameof(Activity), typeof(TemporalActivityViewModel), typeof(TemporalPaneActivity),
				new PropertyMetadata(null, (d, e) => ((TemporalPaneActivity)d).Follow(e.NewValue as TemporalActivityViewModel)));

		/// <summary>The section is tall enough for the table.</summary>
		public bool IsFull
		{
			get => (bool)GetValue(IsFullProperty);
			private set => SetValue(IsFullProperty, value);
		}

		public static readonly DependencyProperty IsFullProperty =
			DependencyProperty.Register(nameof(IsFull), typeof(bool), typeof(TemporalPaneActivity), new PropertyMetadata(false));

		// -- x:Bind helpers --

		public Visibility Shown(bool value) => value ? Visibility.Visible : Visibility.Collapsed;

		public Visibility SummaryShown(bool full, bool has) => !full && has ? Visibility.Visible : Visibility.Collapsed;

		// -- The source line reads red while the live source is lost --

		private void Follow(TemporalActivityViewModel? activity)
		{
			if (_activity is not null) _activity.PropertyChanged -= OnActivityPropertyChanged;
			_activity = activity;
			if (_activity is not null) _activity.PropertyChanged += OnActivityPropertyChanged;
			ApplyLiveState();
		}

		private void OnActivityPropertyChanged(object? sender, PropertyChangedEventArgs e)
		{
			if (e.PropertyName == nameof(TemporalActivityViewModel.LiveFailed)) ApplyLiveState();
		}

		private void ApplyLiveState() =>
			VisualStateManager.GoToState(this, _activity?.LiveFailed == true ? "LiveFailed" : "LiveNormal", false);
	}
}
