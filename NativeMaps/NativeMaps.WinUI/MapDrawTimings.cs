namespace NativeMaps.WinUI
{
	/// <summary>
	/// How long one draw of a <see cref="MapView"/> took on the UI thread, and where the time went. Read it from
	/// <see cref="MapView.LastDrawTimings"/> in a <see cref="MapView.Rendered"/> handler, to see what a slow frame spent.
	/// </summary>
	/// <param name="Total">The whole draw: the camera's step, the parts below, and the camera-changed notifications.</param>
	/// <param name="Tiles">Choosing the tiles to draw, including copying newly loaded ones to the GPU.</param>
	/// <param name="Labels">Placing the labels (which ones fit, and where).</param>
	/// <param name="Layers">Drawing the layers and the labels, including drawing any glyph not drawn before.</param>
	/// <param name="Present">Handing the frame to the screen: smoothing its edges and copying it into the compositor's surface.</param>
	/// <param name="NewGpuTiles">How many tiles were copied to the GPU in this draw.</param>
	public readonly record struct MapDrawTimings(
		TimeSpan Total, TimeSpan Tiles, TimeSpan Labels, TimeSpan Layers, TimeSpan Present, int NewGpuTiles);
}
