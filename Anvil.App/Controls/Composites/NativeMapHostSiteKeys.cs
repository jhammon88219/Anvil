// NATIVE-MAP (bolt-on): the ItemsControl that holds the radar-site keys in NativeMapHost.xaml, with its layout TIMED.
//
// Startup freeze hunt, 2026-12-02: the UI thread is held about 1.5 s while the map-ready "radar" step hands the native map
// every radar site at once. The suspect is building one key per site (two templated Buttons each) in a single layout pass.
// Each measure and arrange that takes at least 5 ms is logged to the radar diag file as "ui sitekeys.layout", with how
// many keys there are and how many show, so a run says what building the keys costs.

using System.Diagnostics;
using System.Linq;
using Anvil.Services;
using Microsoft.UI.Xaml.Controls;
using Windows.Foundation;

namespace Anvil.Controls.Composites
{
	public sealed partial class NativeMapHostSiteKeys : ItemsControl
	{
		private const long LoggedMs = 5;

		protected override Size MeasureOverride(Size availableSize)
		{
			var started = Stopwatch.GetTimestamp();
			var size = base.MeasureOverride(availableSize);
			LogIfSlow("measure", started);
			return size;
		}

		protected override Size ArrangeOverride(Size finalSize)
		{
			var started = Stopwatch.GetTimestamp();
			var size = base.ArrangeOverride(finalSize);
			LogIfSlow("arrange", started);
			return size;
		}

		private void LogIfSlow(string pass, long started)
		{
			var ms = (long)Stopwatch.GetElapsedTime(started).TotalMilliseconds;
			if (ms < LoggedMs) return;
			var keys = Items.OfType<RadarSiteKey>().ToList();
			RadarDiagnostics.Log("ui", "sitekeys.layout", ("pass", pass), ("ms", ms),
				("keys", keys.Count), ("shown", keys.Count(k => k.IsShown)));
		}
	}
}
