using Microsoft.UI.Xaml.Media;
using Windows.UI;

namespace Anvil.Diagnostics
{
	/// <summary>A pick that landed on a colour Anvil has no name for: where it is and why it can't be tuned.</summary>
	public sealed class ThemeTunerUnnamedPick
	{
		public ThemeTunerUnnamedPick(string part, string where, string reason, Color? color, string details)
		{
			Part = part;
			Where = where;
			Reason = reason;
			Hex = color is { } c ? ThemeTunerBrush.ToHex(c) : "";
			Preview = color is { } p ? new SolidColorBrush(p) : null; // a data colour, not the theme's
			Details = details;
		}

		/// <summary>What was clicked: "Border SearchBox, background".</summary>
		public string Part { get; }

		/// <summary>"In RadarAtlas, AtlasWindow".</summary>
		public string Where { get; }

		public string Reason { get; }

		/// <summary>The colour, or empty when it isn't a plain one.</summary>
		public string Hex { get; }

		public bool HasColor => Preview is not null;

		public SolidColorBrush? Preview { get; }

		/// <summary>The Copy details text: everything needed to give this part a name, raw brush keys included.</summary>
		public string Details { get; }
	}
}
