using System.ComponentModel;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Anvil.Models;
using Anvil.ViewModels;
using DragDock.WinUI;

namespace Anvil.Controls.TemporalPanes
{
	/// <summary>PastCast's Casting section (see the XAML header): picks the form its size takes.</summary>
	public sealed partial class TemporalPanePastCastCasting : UserControl
	{
		private PastCastCastingViewModel? _casting;
		private readonly DockSlotWatcher _slot;

		public TemporalPanePastCastCasting()
		{
			InitializeComponent();
			_slot = new DockSlotWatcher(this, PickShape);
			Loaded += (_, _) => FollowCasting(ViewModel?.Casting);
			Unloaded += (_, _) => FollowCasting(null);
		}

		/// <summary>The coordinator view model; set by the template (Controls/DockItemTemplates.xaml).</summary>
		public MapViewModel? ViewModel
		{
			get => (MapViewModel?)GetValue(ViewModelProperty);
			set => SetValue(ViewModelProperty, value);
		}

		public static readonly DependencyProperty ViewModelProperty =
			DependencyProperty.Register(nameof(ViewModel), typeof(MapViewModel), typeof(TemporalPanePastCastCasting), new PropertyMetadata(null, (d, e) =>
			{
				if (d is TemporalPanePastCastCasting { IsLoaded: true } view) view.FollowCasting((e.NewValue as MapViewModel)?.Casting);
			}));

		public PastCastCastingShape Shape
		{
			get => (PastCastCastingShape)GetValue(ShapeProperty);
			private set => SetValue(ShapeProperty, value);
		}

		public static readonly DependencyProperty ShapeProperty =
			DependencyProperty.Register(nameof(Shape), typeof(PastCastCastingShape), typeof(TemporalPanePastCastCasting), new PropertyMetadata(PastCastCastingShape.OneLine));

		public bool HasChoiceNames
		{
			get => (bool)GetValue(HasChoiceNamesProperty);
			private set => SetValue(HasChoiceNamesProperty, value);
		}

		public static readonly DependencyProperty HasChoiceNamesProperty =
			DependencyProperty.Register(nameof(HasChoiceNames), typeof(bool), typeof(TemporalPanePastCastCasting), new PropertyMetadata(false));

		public bool IsCard(PastCastCastingShape shape) => shape == PastCastCastingShape.Card;
		public bool IsLine(PastCastCastingShape shape) => shape != PastCastCastingShape.Card;

		private void FollowCasting(PastCastCastingViewModel? casting)
		{
			if (_casting is not null) _casting.PropertyChanged -= OnCastingChanged;
			_casting = casting;
			if (_casting is not null) _casting.PropertyChanged += OnCastingChanged;
			_slot.Update();
		}

		// With nothing loaded there is no second line, so what is casting has a say in the shape.
		private void OnCastingChanged(object? sender, PropertyChangedEventArgs e)
		{
			if (e.PropertyName == nameof(PastCastCastingViewModel.Words)) _slot.Update();
		}

		private void PickShape()
		{
			var face = ViewModel?.Casting.Words.Face ?? PastCastCastingFace.Nothing;
			Shape = PastCastCastingShapes.For(_slot.Size, face);
			HasChoiceNames = PastCastCastingShapes.HasChoiceNames(Shape, ActualWidth, face);
		}
	}
}
