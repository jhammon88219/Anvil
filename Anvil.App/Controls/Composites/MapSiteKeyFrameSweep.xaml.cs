using Anvil.Controls.Primitives;
using Anvil.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Anvil.Controls.Composites
{
	/// <summary>The beam that turns on the loaded site's key while a new frame is about to show (see the XAML header).</summary>
	public sealed partial class MapSiteKeyFrameSweep : UserControl
	{
		// The face's blue while it stands still (Windows' animation effects off): the wash at its strongest.
		private const double StillWash = 0.35;

		public MapSiteKeyFrameSweep()
		{
			InitializeComponent();
		}

		/// <summary>The loaded key: its name, inks and badge, live, since a site's check can land while the beam turns.</summary>
		public RadarSiteKey? Key
		{
			get => (RadarSiteKey?)GetValue(KeyProperty);
			private set => SetValue(KeyProperty, value);
		}

		public static readonly DependencyProperty KeyProperty =
			DependencyProperty.Register(nameof(Key), typeof(RadarSiteKey), typeof(MapSiteKeyFrameSweep), new PropertyMetadata(null));

		/// <summary>A new frame is about to show.</summary>
		public void Start(RadarSiteKey key)
		{
			StopAnimations();
			Key = key;
			var isMoving = SettingsRowPicking.AnimationsOn;
			Beam.Visibility = isMoving ? Visibility.Visible : Visibility.Collapsed;
			Wash.Opacity = isMoving ? 0 : StillWash;
			Visibility = Visibility.Visible;
			if (!isMoving) return;
			TurnStoryboard.Begin();
			StartStoryboard.Begin();
		}

		/// <summary>The wait is over. <paramref name="isShown"/>: with the new frame on the map.</summary>
		public void Stop(bool isShown)
		{
			if (Visibility == Visibility.Collapsed) return;
			if (Beam.Visibility == Visibility.Collapsed) Hide();
			else if (isShown) ShownStoryboard.Begin();
			else EndStoryboard.Begin();
		}

		private void OnEnded(object? sender, object e) => Hide();

		private void Hide()
		{
			Visibility = Visibility.Collapsed;
			StopAnimations();
		}

		// A stopped storyboard gives its property back to the element's own value.
		private void StopAnimations()
		{
			StartStoryboard.Stop();
			TurnStoryboard.Stop();
			EndStoryboard.Stop();
			ShownStoryboard.Stop();
		}
	}
}
