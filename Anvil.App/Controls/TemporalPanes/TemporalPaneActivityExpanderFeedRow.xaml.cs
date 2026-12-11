using System.ComponentModel;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Anvil.ViewModels;

namespace Anvil.Controls.TemporalPanes
{
	/// <summary>
	/// One row of the activity expander's FEED table, or its labels (<see cref="IsHeader"/>) - see the XAML header.
	/// </summary>
	public sealed partial class TemporalPaneActivityExpanderFeedRow : UserControl
	{
		private FeedStatus? _watched;

		public TemporalPaneActivityExpanderFeedRow()
		{
			InitializeComponent();
			Loaded += (_, _) => Watch(Status); // re-watch after an unload (Unloaded drops it)
			Unloaded += (_, _) => Watch(null);
		}

		/// <summary>The feed this row shows (null on the label row).</summary>
		public FeedStatus? Status
		{
			get => (FeedStatus?)GetValue(StatusProperty);
			set => SetValue(StatusProperty, value);
		}

		public static readonly DependencyProperty StatusProperty =
			DependencyProperty.Register(nameof(Status), typeof(FeedStatus), typeof(TemporalPaneActivityExpanderFeedRow),
				new PropertyMetadata(null, (d, e) => ((TemporalPaneActivityExpanderFeedRow)d).Watch(e.NewValue as FeedStatus)));

		/// <summary>True = the table's fixed column labels (FEED, LAST, NEXT); never lifts on hover.</summary>
		public bool IsHeader
		{
			get => (bool)GetValue(IsHeaderProperty);
			set => SetValue(IsHeaderProperty, value);
		}

		public static readonly DependencyProperty IsHeaderProperty =
			DependencyProperty.Register(nameof(IsHeader), typeof(bool), typeof(TemporalPaneActivityExpanderFeedRow), new PropertyMetadata(false));

		// -- x:Bind helpers --

		public Visibility Shown(bool value) => value ? Visibility.Visible : Visibility.Collapsed;

		public Visibility RowShown(bool isHeader, FeedStatus? status) => !isHeader && status is not null ? Visibility.Visible : Visibility.Collapsed;

		// The hover hint (how often the feed checks); none on the label row or before the first schedule.
		public object? TipOf(string? hint) => string.IsNullOrEmpty(hint) ? null : hint;

		// -- Hover lift (data rows only) --

		private void OnPointerEntered(object sender, PointerRoutedEventArgs e)
		{
			if (!IsHeader) VisualStateManager.GoToState(this, "PointerOver", true);
		}

		private void OnPointerExited(object sender, PointerRoutedEventArgs e) =>
			VisualStateManager.GoToState(this, "Normal", true);

		// -- A failed feed's row goes red (FailStates); the picked feed's row is shaded (PickStates) --

		private void Watch(FeedStatus? status)
		{
			if (_watched is not null) _watched.PropertyChanged -= OnStatusChanged;
			_watched = status;
			if (_watched is not null) _watched.PropertyChanged += OnStatusChanged;
			ApplyStates();
		}

		private void OnStatusChanged(object? sender, PropertyChangedEventArgs e)
		{
			if (e.PropertyName is nameof(FeedStatus.State) or nameof(FeedStatus.IsPicked)) ApplyStates();
		}

		private void ApplyStates()
		{
			VisualStateManager.GoToState(this, _watched?.State == FeedState.Failed ? "Failed" : "Working", false);
			VisualStateManager.GoToState(this, _watched?.IsPicked == true ? "Picked" : "NotPicked", false);
		}
	}
}
