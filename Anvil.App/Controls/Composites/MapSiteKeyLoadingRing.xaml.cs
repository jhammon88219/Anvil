using System;
using Anvil.Controls.Primitives;
using Anvil.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Anvil.Controls.Composites
{
	/// <summary>The ring round a loading radar site's key (see the XAML header): fills over the expected time, walks when the
	/// load runs over it, and fades once the picture is up.</summary>
	public sealed partial class MapSiteKeyLoadingRing : UserControl
	{
		public MapSiteKeyLoadingRing()
		{
			InitializeComponent();
		}

		/// <summary>The key being loaded: the ring wears its status ink, live, since a site's check can land mid-load.</summary>
		public RadarSiteKey? Key
		{
			get => (RadarSiteKey?)GetValue(KeyProperty);
			private set => SetValue(KeyProperty, value);
		}

		public static readonly DependencyProperty KeyProperty =
			DependencyProperty.Register(nameof(Key), typeof(RadarSiteKey), typeof(MapSiteKeyLoadingRing), new PropertyMetadata(null));

		/// <summary>A load began: fill over <paramref name="seconds"/>. Starts again if a ring is already running.</summary>
		public void Start(RadarSiteKey key, double seconds)
		{
			StopAnimations();
			Key = key;
			Rings.Opacity = 1;
			WalkRing.Visibility = Visibility.Collapsed;
			FillRing.Visibility = Visibility.Visible;
			Visibility = Visibility.Visible;
			FillAnimation.Duration = new Duration(TimeSpan.FromSeconds(seconds));
			FillStoryboard.Begin();
		}

		/// <summary>The load ended. <paramref name="isShown"/>: with its picture up, so the ring completes before it goes.</summary>
		public void Stop(bool isShown)
		{
			if (Visibility == Visibility.Collapsed) return;
			StopAnimations();
			if (!isShown || !SettingsRowPicking.AnimationsOn)
			{
				Visibility = Visibility.Collapsed;
				return;
			}
			WalkRing.Visibility = Visibility.Collapsed;
			FillRing.Visibility = Visibility.Visible;
			FillRing.StrokeDashOffset = 0;
			ShownStoryboard.Begin();
		}

		// A stopped storyboard gives its property back to the element's own value.
		private void StopAnimations()
		{
			FillStoryboard.Stop();
			WalkStoryboard.Stop();
			ShownStoryboard.Stop();
			FillRing.StrokeDashOffset = 47.2; // empty
		}

		// The expected time is up and the picture is not.
		private void OnFillCompleted(object? sender, object e)
		{
			FillRing.Visibility = Visibility.Collapsed;
			WalkRing.Visibility = Visibility.Visible;
			// With Windows' animation effects off the dashes stand still.
			if (SettingsRowPicking.AnimationsOn) WalkStoryboard.Begin();
		}

		private void OnShownCompleted(object? sender, object e) => Visibility = Visibility.Collapsed;
	}
}
