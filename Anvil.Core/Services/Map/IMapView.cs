using System.Threading.Tasks;

namespace Anvil.Services
{
	/// <summary>
	/// The seam that used to run MapService's script commands in the WebView2-hosted MapLibre page. That page was archived
	/// with radar engine V1 (2026-12-04, Archive/RadarEngineV1), so nothing in the app attaches one any more: MapService
	/// starts on <see cref="NoMapPage"/> and its script commands go nowhere. Pruning those commands (and this seam) is the
	/// archive's follow-up pass; see Archive/RadarEngineV1/README.md.
	/// </summary>
	public interface IMapView
	{
		/// <summary>
		/// Runs the given JavaScript against the hosted map and returns its result.
		/// Only valid once the map has finished initializing.
		/// </summary>
		Task<string> RunScriptAsync(string javaScript);
	}

	/// <summary>No map page: every script is dropped and answers an empty result (what a missing page answered before).</summary>
	public sealed class NoMapPage : IMapView
	{
		public static NoMapPage Instance { get; } = new();

		private NoMapPage() { }

		public Task<string> RunScriptAsync(string javaScript) => Task.FromResult(string.Empty);
	}
}
