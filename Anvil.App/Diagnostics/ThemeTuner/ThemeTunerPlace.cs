using CommunityToolkit.Mvvm.ComponentModel;

namespace Anvil.Diagnostics
{
	/// <summary>One row of the tuner's side list: a place in Anvil, with a dot while any of its colours is edited.</summary>
	public sealed partial class ThemeTunerPlace : ObservableObject
	{
		internal ThemeTunerPlace(ThemeTunerPlaceInfo info)
		{
			Info = info;
		}

		internal ThemeTunerPlaceInfo Info { get; }

		public string Title => Info.Title;

		public bool IsShadows => Info.Title == ThemeTunerCatalogue.ShadowsTitle;

		private bool _isEdited;

		public bool IsEdited
		{
			get => _isEdited;
			set => SetProperty(ref _isEdited, value);
		}

		/// <summary>What a screen reader says for the row (a ListView item reads its data item's text).</summary>
		public override string ToString() => Title;
	}
}
