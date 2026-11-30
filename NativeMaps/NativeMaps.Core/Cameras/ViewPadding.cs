namespace NativeMaps.Core.Cameras
{
	/// <summary>
	/// Room to leave at each edge of the view, in pixels, when framing something: for panels or bars drawn over the map.
	/// </summary>
	public readonly record struct ViewPadding(double Left, double Top, double Right, double Bottom)
	{
		/// <summary>The same room on every side.</summary>
		public static ViewPadding All(double pixels) => new(pixels, pixels, pixels, pixels);
	}
}
