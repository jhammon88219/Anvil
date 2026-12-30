using System;
using DragDock;

namespace Anvil.Models
{
	/// <summary>What a mode's Layers section shows.</summary>
	public enum LayerKeysForm
	{
		/// <summary>A key for each layer with only its mark, in one row.</summary>
		Icons,

		/// <summary>A key for each layer with an eye and its short name, in as many rows as it takes.</summary>
		Names,

		/// <summary>A key for each layer with an eye and its whole name, in one row.</summary>
		FullNames,

		/// <summary>The list: a row for each layer, to open, to drag into another order, with its slider.</summary>
		List,
	}

	/// <summary>How much of a layer is on the map.</summary>
	public enum LayerKeyState
	{
		Hidden,
		PartlyShown,
		Shown,
	}

	/// <summary>What a Layers section shows for its size (canvas row 27, 2026-12-29).</summary>
	/// <param name="Form">The list, or which kind of keys.</param>
	/// <param name="Across">How many keys go side by side.</param>
	public readonly record struct LayerKeysLayout(LayerKeysForm Form, int Across)
	{
		/// <summary>The room between keys, both ways.</summary>
		public const double Gap = 4;

		// Sizes come from the section's share of the window, so one meant to fit exactly can be a hair too small.
		private const double Slack = 1;

		// What the view keeps clear at its two ends: 15 and 15 in a section, 4 and 6 in a strip.
		private const double SectionEnds = 30, StripEnds = 10;

		// The narrowest key that holds an eye and the longest short name ("Warnings"), and one that holds that name with its percent too.
		private const double NameWidth = 84, FullNameWidth = 140;

		// The list: a row is 30 high and 8 from the next, with 5 under the last. It shows from four rows up, and scrolls for the rest.
		private const double ListRow = 38, ListLess = 3;
		private const int ListRows = 4;

		// A row of keys is 28 high and 4 from the next. 5 over the rows' own height leaves room for the last one's opacity line to grow.
		private const double KeyRow = 32, KeysMore = 5;

		/// <summary>How high the view has to be for this many rows of keys.</summary>
		public static double KeysHeight(int rows) => rows * KeyRow + KeysMore;

		/// <summary>How high it has to be for this many rows of the list.</summary>
		public static double ListHeight(int rows) => rows * ListRow - ListLess;

		/// <param name="view">The room it has. A strip is one row of keys, whatever its height.</param>
		/// <param name="layers">How many layers the mode has, ghost rows not counted.</param>
		public static LayerKeysLayout For(DockViewSize view, int layers)
		{
			var isStrip = view.IsStrip;
			var count = Math.Max(1, layers);
			var room = view.Height + Slack;
			if (!isStrip && room >= ListHeight(Math.Min(ListRows, count))) { return new(LayerKeysForm.List, 1); }

			var across = view.Width + Slack - (isStrip ? StripEnds : SectionEnds) + Gap;
			var each = across / count - Gap;
			if (each >= FullNameWidth) { return new(LayerKeysForm.FullNames, count); }
			if (each >= NameWidth) { return new(LayerKeysForm.Names, count); }

			var inRow = (int)(across / (NameWidth + Gap));
			if (!isStrip && inRow > 0)
			{
				var rows = (count + inRow - 1) / inRow;
				if (room >= KeysHeight(rows)) { return new(LayerKeysForm.Names, inRow); }
			}
			return new(LayerKeysForm.Icons, count);
		}

		/// <summary>From a layer's select-all box: ticked, part ticked (null) or not.</summary>
		public static LayerKeyState StateOf(bool? isChecked) => isChecked switch
		{
			true => LayerKeyState.Shown,
			false => LayerKeyState.Hidden,
			null => LayerKeyState.PartlyShown,
		};

		/// <summary>A layer's name for a key too narrow for the whole one.</summary>
		/// <param name="layerId">One of <see cref="LayerOrder"/>'s ids.</param>
		/// <param name="name">Its whole name, for a layer that has no shorter one.</param>
		public static string ShortName(string layerId, string name) => layerId switch
		{
			LayerOrder.Cells => "Cells",
			LayerOrder.Reports => "Reports",
			LayerOrder.Damage => "Damage",
			LayerOrder.Discussions => "Meso",
			LayerOrder.Outlook => "Outlook",
			LayerOrder.ModelField => "Range",
			_ => name,
		};
	}
}
