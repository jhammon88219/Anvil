using System.ComponentModel;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.UI.Text;
using Anvil.Models;
using Anvil.ViewModels;

namespace Anvil.Controls.TemporalPanes
{
	/// <summary>The low forms of PastCast's Casting section (see the XAML header). Its buttons do what the card's do, through the card's own
	/// methods.</summary>
	public sealed partial class TemporalPanePastCastCastingLine : UserControl
	{
		private PastCastCastingViewModel? _casting;

		public TemporalPanePastCastCastingLine()
		{
			InitializeComponent();
			Loaded += (_, _) => FollowCasting(ViewModel?.Casting);
			Unloaded += (_, _) => FollowCasting(null); // the view model outlives this
		}

		public MapViewModel? ViewModel
		{
			get => (MapViewModel?)GetValue(ViewModelProperty);
			set => SetValue(ViewModelProperty, value);
		}

		public static readonly DependencyProperty ViewModelProperty =
			DependencyProperty.Register(nameof(ViewModel), typeof(MapViewModel), typeof(TemporalPanePastCastCastingLine), new PropertyMetadata(null, (d, e) =>
			{
				if (d is TemporalPanePastCastCastingLine { IsLoaded: true } line) line.FollowCasting((e.NewValue as MapViewModel)?.Casting);
			}));

		/// <summary>Any but Card.</summary>
		public PastCastCastingShape Shape
		{
			get => (PastCastCastingShape)GetValue(ShapeProperty);
			set => SetValue(ShapeProperty, value);
		}

		public static readonly DependencyProperty ShapeProperty =
			DependencyProperty.Register(nameof(Shape), typeof(PastCastCastingShape), typeof(TemporalPanePastCastCastingLine),
				new PropertyMetadata(PastCastCastingShape.OneLine, (d, _) => ((TemporalPanePastCastCastingLine)d).ShowStates()));

		/// <summary>The two choices show their names, not only their marks.</summary>
		public bool HasChoiceNames
		{
			get => (bool)GetValue(HasChoiceNamesProperty);
			set => SetValue(HasChoiceNamesProperty, value);
		}

		public static readonly DependencyProperty HasChoiceNamesProperty =
			DependencyProperty.Register(nameof(HasChoiceNames), typeof(bool), typeof(TemporalPanePastCastCastingLine),
				new PropertyMetadata(false, (d, _) => ((TemporalPanePastCastCastingLine)d).ShowStates()));

		// -- x:Bind helpers --

		public Visibility Shown(bool on) => on ? Visibility.Visible : Visibility.Collapsed;

		// A title is bold; a hint and an error are plain words.
		public FontWeight TitleWeight(PastCastCastingFace face) =>
			face is PastCastCastingFace.Nothing or PastCastCastingFace.Failed ? FontWeights.Normal : FontWeights.SemiBold;

		public string TimeframeTip(string name) => $"{name}: pick the date, start time and length to replay";

		// -- The visual states (their brushes are theme brushes, which can't be resolved here) --

		private void FollowCasting(PastCastCastingViewModel? casting)
		{
			if (_casting is not null) _casting.PropertyChanged -= OnCastingChanged;
			_casting = casting;
			if (_casting is not null) _casting.PropertyChanged += OnCastingChanged;
			ShowStates();
		}

		private void OnCastingChanged(object? sender, PropertyChangedEventArgs e)
		{
			if (e.PropertyName == nameof(PastCastCastingViewModel.Words)) ShowStates();
		}

		private void ShowStates()
		{
			VisualStateManager.GoToState(this, Shape.ToString(), false);
			VisualStateManager.GoToState(this, HasChoiceNames ? "ChoiceNames" : "ChoiceMarks", false);
			VisualStateManager.GoToState(this, _casting?.Words.Face switch
			{
				null or PastCastCastingFace.Nothing => "NoLoad",
				PastCastCastingFace.Failed => "FailedLoad",
				_ => "HasLoad",
			}, false);
		}

		// -- The buttons --

		private async void OnTimeframeClick(object sender, RoutedEventArgs e)
		{
			if (ViewModel is { } map) await TemporalPanePastCastCastingCard.OpenTimeframeAsync(this, map);
		}

		private void OnOpenAtlasClick(object sender, RoutedEventArgs e) => ViewModel?.OpenAtlasOnEvents();

		private async void OnLoadAgainClick(object sender, RoutedEventArgs e)
		{
			if (ViewModel?.Radar is { } radar) await TemporalPanePastCastCastingCard.LoadAsync(this, radar);
		}

		private void OnClearClick(object sender, RoutedEventArgs e) => ViewModel?.ClearPastCastTimeframe();
	}
}
