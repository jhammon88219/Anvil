using System;
using System.ComponentModel;
using Anvil.Models;
using Anvil.ViewModels;
using DragDock;
using DragDock.WinUI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Anvil.Controls.TemporalPanes
{
	/// <summary>What the Selected Details section shows, docked or floating (see the XAML header).</summary>
	public sealed partial class TemporalPaneSelectedDetailsContent : UserControl
	{
		private DockSlot? _slot;
		private MapViewModel? _followed;

		public TemporalPaneSelectedDetailsContent()
		{
			InitializeComponent();
			// In code because XAML's own size trigger looks at the whole window, and this follows its section.
			SizeChanged += (_, _) => ShowShape();
			Loaded += (_, _) =>
			{
				FollowSlot(DockSlot.Of(this));
				FollowDetails(ViewModel);
			};
			Unloaded += (_, _) =>
			{
				FollowSlot(null);
				FollowDetails(null);
			};
		}

		public MapViewModel? ViewModel
		{
			get => (MapViewModel?)GetValue(ViewModelProperty);
			set => SetValue(ViewModelProperty, value);
		}

		public static readonly DependencyProperty ViewModelProperty =
			DependencyProperty.Register(nameof(ViewModel), typeof(MapViewModel), typeof(TemporalPaneSelectedDetailsContent),
				new PropertyMetadata(null, (d, e) =>
				{
					var view = (TemporalPaneSelectedDetailsContent)d;
					if (view.IsLoaded) view.FollowDetails(e.NewValue as MapViewModel);
				}));

		/// <summary>What shows now.</summary>
		public SelectedDetailsShape Shape
		{
			get => (SelectedDetailsShape)GetValue(ShapeProperty);
			private set => SetValue(ShapeProperty, value);
		}

		public static readonly DependencyProperty ShapeProperty =
			DependencyProperty.Register(nameof(Shape), typeof(SelectedDetailsShape), typeof(TemporalPaneSelectedDetailsContent),
				new PropertyMetadata(SelectedDetailsShape.None));

		// The action ("Load radar here" on a storm report) just runs: the section stays where it is.
		private void OnActionClicked(object? sender, EventArgs e) => ViewModel?.ClickedDetails?.Action?.Invoke();

		// -- What shows: by its size, whether the section has a title row or a grip, and what is selected --

		private void FollowSlot(DockSlot? slot)
		{
			if (_slot is not null) _slot.ShapeChanged -= OnSlotShapeChanged;
			_slot = slot;
			if (_slot is not null) _slot.ShapeChanged += OnSlotShapeChanged;
			ShowShape();
		}

		private void OnSlotShapeChanged(object? sender, EventArgs e) => ShowShape();

		private void FollowDetails(MapViewModel? viewModel)
		{
			if (_followed is not null) _followed.PropertyChanged -= OnViewModelPropertyChanged;
			_followed = viewModel;
			if (_followed is not null) _followed.PropertyChanged += OnViewModelPropertyChanged;
			ShowShape();
		}

		private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
		{
			if (e.PropertyName == nameof(MapViewModel.ClickedDetails)) ShowShape();
		}

		private void ShowShape()
		{
			if (ActualWidth <= 0 || ActualHeight <= 0) return;
			var isStrip = _slot?.Shape == DockShape.Strip;
			VisualStateManager.GoToState(this, isStrip ? "Strip" : "Section", false);
			var details = ViewModel?.ClickedDetails;
			Shape = SelectedDetailsShapes.For(ActualWidth, ActualHeight, isStrip, details is not null, details is { HasBand: true });
		}

		// -- x:Bind helpers --

		public bool IsEmpty(SelectedDetailsShape shape) => shape is SelectedDetailsShape.Empty or SelectedDetailsShape.EmptyLine;

		public string HintText(SelectedDetailsShape shape) => shape == SelectedDetailsShape.EmptyLine
			? "Click a mark on the map to read it here"
			: "Click a warning, storm report or other mark on the map to read it here";

		public TextWrapping HintWrapping(SelectedDetailsShape shape) =>
			shape == SelectedDetailsShape.EmptyLine ? TextWrapping.NoWrap : TextWrapping.Wrap;

		public bool IsLine(SelectedDetailsShape shape) => shape is SelectedDetailsShape.Line or SelectedDetailsShape.LineWide;

		public bool IsWideLine(SelectedDetailsShape shape) => shape == SelectedDetailsShape.LineWide;

		public bool IsCard(SelectedDetailsShape shape) =>
			shape is SelectedDetailsShape.ShortHeading or SelectedDetailsShape.Heading or SelectedDetailsShape.Text;

		public bool IsShortHeading(SelectedDetailsShape shape) => shape == SelectedDetailsShape.ShortHeading;

		public bool IsText(SelectedDetailsShape shape) => shape == SelectedDetailsShape.Text;

		public bool IsBeside(SelectedDetailsShape shape) => shape == SelectedDetailsShape.Beside;

		public int HeadingRows(SelectedDetailsShape shape) => IsText(shape) ? 1 : 2;
	}
}
