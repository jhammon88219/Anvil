using System.Collections.Generic;

namespace Anvil.Diagnostics
{
	/// <summary>One block of the tuner's right side: a place's title, its note, its rows, and what isn't loaded yet.</summary>
	public sealed class ThemeTunerGroup
	{
		public ThemeTunerGroup(string title, string note, string missing, IReadOnlyList<ThemeTunerBrush> rows)
		{
			Title = title;
			Note = note;
			Missing = missing;
			Rows = rows;
		}

		public string Title { get; }

		/// <summary>One line under the title, or empty.</summary>
		public string Note { get; }

		/// <summary>The parts whose control has not been loaded, so there is no brush to change yet; or empty.</summary>
		public string Missing { get; }

		public IReadOnlyList<ThemeTunerBrush> Rows { get; }
	}
}
