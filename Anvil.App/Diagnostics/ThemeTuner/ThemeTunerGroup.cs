using System.Collections.Generic;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Anvil.Diagnostics
{
	/// <summary>One section of the Theme Tuner's list: a group title, an optional note, and its rows.</summary>
	public sealed partial class ThemeTunerGroup : ObservableObject
	{
		public ThemeTunerGroup(string title, string note, IReadOnlyList<ThemeTunerBrush> rows, bool isExpanded)
		{
			Title = title;
			Note = note;
			Rows = rows;
			_isExpanded = isExpanded;
		}

		public string Title { get; }

		/// <summary>A one-line caution under the header (e.g. "shared by every ToggleSwitch"), or empty.</summary>
		public string Note { get; }

		public bool HasNote => Note.Length > 0;

		public IReadOnlyList<ThemeTunerBrush> Rows { get; }

		/// <summary>The header's right-hand summary: "12 brushes, 5 on screen, 2 edited".</summary>
		public string Summary
		{
			get
			{
				int onScreen = Rows.Count(r => r.IsOnScreen);
				int edited = Rows.Count(r => r.IsEdited);
				var text = $"{Rows.Count}, {onScreen} on screen";
				return edited > 0 ? text + $", {edited} edited" : text;
			}
		}

		private bool _isExpanded;

		public bool IsExpanded
		{
			get => _isExpanded;
			set => SetProperty(ref _isExpanded, value);
		}

		/// <summary>Re-reads the summary after an edit or a scan.</summary>
		public void RefreshSummary() => OnPropertyChanged(nameof(Summary));
	}
}
