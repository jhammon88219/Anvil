using System;
using Anvil.Controls.TemporalPanes.DragMoveLayerExpanders;
using Anvil.Models;
using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.UI.Xaml;

namespace Anvil.Controls.TemporalPanes.TemporalPaneLayers
{
	/// <summary>
	/// What a layer's key shows and does. It has nothing of its own: it reads the layer's row in the list and clicks that row's eye, so the
	/// two can't disagree. It lives as long as the row does.
	/// </summary>
	public sealed partial class TemporalPaneLayerKeyItem : ObservableObject
	{
		private LayerKeysForm _form = LayerKeysForm.Icons;

		internal TemporalPaneLayerKeyItem(DragMoveLayerExpander row)
		{
			Row = row;
			Follow(DragMoveLayerExpander.IsCheckedProperty, nameof(State), nameof(SpokenName));
			Follow(DragMoveLayerExpander.HintProperty, nameof(State), nameof(SpokenName), nameof(IsEnabled), nameof(IsOpacityEnabled), nameof(Tip));
			Follow(DragMoveLayerExpander.IsCheckBoxEnabledProperty, nameof(State), nameof(SpokenName), nameof(IsEnabled));
			Follow(DragMoveLayerExpander.IsOpacityEnabledProperty, nameof(IsOpacityEnabled));
			Follow(DragMoveLayerExpander.OpacityValueProperty, nameof(Opacity), nameof(Percent));
		}

		internal DragMoveLayerExpander Row { get; }

		public string LayerId => Row.LayerId;
		public string Name => Row.Header;
		public string ShortName => LayerKeysLayout.ShortName(LayerId, Name);

		/// <summary>Which kind of key: the section's size says (LayerKeysLayout).</summary>
		public LayerKeysForm Form
		{
			get => _form;
			set
			{
				if (!SetProperty(ref _form, value)) { return; }
				OnPropertyChanged(nameof(Tip));
			}
		}

		/// <summary>A layer that has nothing to show here (greyed, or its data is not in yet) is not on the map, whatever its eye says.</summary>
		public LayerKeyState State => !IsEnabled ? LayerKeyState.Hidden : LayerKeysLayout.StateOf(Row.IsChecked);

		public bool IsEnabled => Row.IsCheckBoxEnabled && !IsGreyed;
		public bool IsOpacityEnabled => Row.IsOpacityEnabled && !IsGreyed;

		public double Opacity
		{
			get => Row.OpacityValue;
			set => Row.OpacityValue = value;
		}

		public string Percent => $"{Math.Round(Opacity * 100):0}%";

		/// <summary>What pointing at the key says: why it is greyed, else its name where the key has no room for it, else what a click does.</summary>
		public string Tip => IsGreyed ? $"{Name}. {Row.Hint}" : Form == LayerKeysForm.Icons ? Name : Row.CheckBoxToolTip ?? Name;

		/// <summary>What a screen reader says for the key.</summary>
		public string SpokenName => State switch
		{
			LayerKeyState.Shown => $"{Name}, shown",
			LayerKeyState.PartlyShown => $"{Name}, partly shown",
			_ => $"{Name}, hidden",
		};

		public string SpokenOpacityName => $"{Name} opacity";

		/// <summary>The key was clicked: the same as a click on the row's eye.</summary>
		public void Click() => Row.ClickBox();

		private bool IsGreyed => !string.IsNullOrEmpty(Row.Hint);

		private void Follow(DependencyProperty property, params string[] mine) =>
			Row.RegisterPropertyChangedCallback(property, (_, _) =>
			{
				foreach (var name in mine) { OnPropertyChanged(name); }
			});
	}
}
