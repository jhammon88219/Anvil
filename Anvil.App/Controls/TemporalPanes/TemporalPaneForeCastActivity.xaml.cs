using System;
using System.Collections.Specialized;
using System.ComponentModel;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Anvil.Models;
using Anvil.ViewModels;
using DragDock;
using DragDock.WinUI;

namespace Anvil.Controls.TemporalPanes
{
	/// <summary>
	/// ForeCast's Activity section (see the XAML header). Everything it says is <see cref="TemporalActivityViewModel"/>'s; this draws it, as
	/// much as its size takes.
	/// </summary>
	public sealed partial class TemporalPaneForeCastActivity : UserControl
	{
		private TemporalActivityViewModel? _activity;
		private DockSlot? _slot;

		public TemporalPaneForeCastActivity()
		{
			InitializeComponent();
			// In code because XAML's own size trigger looks at the whole window, and this follows its section.
			SizeChanged += (_, _) => ShowShape();
			// Follow on Loaded too: the visual states only apply once the control is in the tree, and one that is unloaded and
			// loaded again keeps the same Activity (no property change to follow it again).
			Loaded += (_, _) =>
			{
				FollowSlot(DockSlot.Of(this));
				FollowActivity(Activity);
			};
			Unloaded += (_, _) =>
			{
				FollowSlot(null);
				FollowActivity(null);
			};
		}

		/// <summary>ForeCast's activity (MapViewModel.ForeCastActivity).</summary>
		public TemporalActivityViewModel? Activity
		{
			get => (TemporalActivityViewModel?)GetValue(ActivityProperty);
			set => SetValue(ActivityProperty, value);
		}

		public static readonly DependencyProperty ActivityProperty =
			DependencyProperty.Register(nameof(Activity), typeof(TemporalActivityViewModel), typeof(TemporalPaneForeCastActivity),
				new PropertyMetadata(null, (d, e) => ((TemporalPaneForeCastActivity)d).FollowActivity(e.NewValue as TemporalActivityViewModel)));

		// -- x:Bind helpers --

		public Visibility HasText(string text) => string.IsNullOrEmpty(text) ? Visibility.Collapsed : Visibility.Visible;

		// -- What shows: by its size, whether the section has a title row or a grip, and how many feeds there are --

		private void FollowSlot(DockSlot? slot)
		{
			if (_slot is not null) _slot.ShapeChanged -= OnShapeChanged;
			_slot = slot;
			if (_slot is not null) _slot.ShapeChanged += OnShapeChanged;
			ShowShape();
		}

		private void OnShapeChanged(object? sender, EventArgs e) => ShowShape();

		private void ShowShape()
		{
			if (ActualWidth <= 0 || ActualHeight <= 0) return;
			var shape = ForeCastActivityShapes.For(ActualWidth, ActualHeight, _slot?.Shape == DockShape.Strip, Activity?.Feeds.Count ?? 0);
			VisualStateManager.GoToState(this, shape.ToString(), false);
		}

		// -- The red states follow the activity --

		private void FollowActivity(TemporalActivityViewModel? activity)
		{
			if (_activity is not null)
			{
				_activity.PropertyChanged -= OnActivityPropertyChanged;
				_activity.Feeds.CollectionChanged -= OnFeedsChanged;
			}
			_activity = activity;
			if (_activity is not null)
			{
				_activity.PropertyChanged += OnActivityPropertyChanged;
				_activity.Feeds.CollectionChanged += OnFeedsChanged;
			}
			ApplyFailedStates();
			ShowShape();
		}

		// Short Range brings the HRRR's row and takes it away.
		private void OnFeedsChanged(object? sender, NotifyCollectionChangedEventArgs e) => ShowShape();

		private void OnActivityPropertyChanged(object? sender, PropertyChangedEventArgs e)
		{
			if (e.PropertyName is nameof(TemporalActivityViewModel.LiveFailed) or nameof(TemporalActivityViewModel.SummaryHasFailure)) ApplyFailedStates();
		}

		private void ApplyFailedStates()
		{
			VisualStateManager.GoToState(this, _activity?.SummaryHasFailure == true ? "SummaryFailed" : "SummaryNormal", false);
			VisualStateManager.GoToState(this, _activity?.LiveFailed == true ? "LiveFailed" : "LiveNormal", false);
		}
	}
}
