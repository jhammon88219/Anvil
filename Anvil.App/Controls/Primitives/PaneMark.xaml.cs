using Anvil.Models;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Anvil.Controls.Primitives
{
	/// <summary>
	/// Which map pane something is about, as a small picture of the layout (see the XAML header).
	/// </summary>
	public sealed partial class PaneMark : UserControl
	{
		public PaneMark()
		{
			InitializeComponent();
		}

		public PaneLayout Layout
		{
			get => (PaneLayout)GetValue(LayoutProperty);
			set => SetValue(LayoutProperty, value);
		}

		public static readonly DependencyProperty LayoutProperty =
			DependencyProperty.Register(nameof(Layout), typeof(PaneLayout), typeof(PaneMark), new PropertyMetadata(PaneLayout.Single));

		/// <summary>The pane whose block is solid, 0 to 3.</summary>
		public int Pane
		{
			get => (int)GetValue(PaneProperty);
			set => SetValue(PaneProperty, value);
		}

		public static readonly DependencyProperty PaneProperty =
			DependencyProperty.Register(nameof(Pane), typeof(int), typeof(PaneMark), new PropertyMetadata(0));

		/// <summary>The number and arrow keys change this pane: its block takes the accent color.</summary>
		public bool IsPicked
		{
			get => (bool)GetValue(IsPickedProperty);
			set => SetValue(IsPickedProperty, value);
		}

		public static readonly DependencyProperty IsPickedProperty =
			DependencyProperty.Register(nameof(IsPicked), typeof(bool), typeof(PaneMark), new PropertyMetadata(false));

		public Visibility PickedVisibility(bool picked) => picked ? Visibility.Visible : Visibility.Collapsed;

		// CellOf's 0 or 2 to this mark's 0 or 1.
		public int PickedRow(PaneLayout layout, int pane) => layout.CellOf(pane).Row / 2;

		public int PickedColumn(PaneLayout layout, int pane) => layout.CellOf(pane).Column / 2;

		public Visibility MarkVisibility(PaneLayout layout) => layout == PaneLayout.Single ? Visibility.Collapsed : Visibility.Visible;

		public Visibility BottomVisibility(PaneLayout layout) => layout == PaneLayout.Quad ? Visibility.Visible : Visibility.Collapsed;

		public int BlockRows(PaneLayout layout) => layout == PaneLayout.Quad ? 1 : 2;

		// Row and column are PaneLayoutInfo's (0 or 2, 1 is the groove), so the mark can't disagree with the map.
		public double BlockOpacity(PaneLayout layout, int pane, int row, int column)
		{
			var cell = layout.CellOf(pane);
			return cell.Row == row && cell.Column == column ? 1.0 : 0.25;
		}
	}
}
