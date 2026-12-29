using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace DragDock.WinUI
{
	/// <summary>The frame of one docked section (see the XAML header).</summary>
	internal sealed partial class DockHostCell : UserControl
	{
		public DockHostCell()
		{
			InitializeComponent();
		}

		/// <summary>What it shows. The host changes what is in it as sections move, and reuses the frame.</summary>
		public DockCellPlace? Cell
		{
			get => (DockCellPlace?)GetValue(CellProperty);
			set => SetValue(CellProperty, value);
		}

		public static readonly DependencyProperty CellProperty =
			DependencyProperty.Register(nameof(Cell), typeof(DockCellPlace), typeof(DockHostCell), new PropertyMetadata(null));

		/// <summary>What moves it and has the menu: its title row, or its grip, or the row its tabs are in.</summary>
		public DockDragHandle Title => Cell switch
		{
			{ HasGrip: true } => DockHostCellGrip,
			{ HasTopTabs: true } => DockHostCellTopTabsRun,
			_ => DockHostCellTitle,
		};

		// -- x:Bind helpers --

		public Visibility ShownWhen(bool on) => on ? Visibility.Visible : Visibility.Collapsed;

		public Visibility FootTabsWhen(bool hasTabs, bool areOnTop) => ShownWhen(hasTabs && !areOnTop);

		// With a hole in it, the surface is DockHostCellOpenSurface's.
		public Brush? SurfaceOf(Geometry? open, Brush? surface) => open is null ? surface : null;

		// The grip: as high as a strip, as wide as a column, and GripLength the other way.
		private const double GripLength = 20;

		public double GripWidth(DockShape shape) => shape == DockShape.Column ? double.NaN : GripLength;

		public double GripHeight(DockShape shape) => shape == DockShape.Column ? GripLength : double.NaN;

		public HorizontalAlignment GripAcross(DockShape shape) => shape == DockShape.Column ? HorizontalAlignment.Stretch : HorizontalAlignment.Left;

		public VerticalAlignment GripDown(DockShape shape) => shape == DockShape.Column ? VerticalAlignment.Top : VerticalAlignment.Stretch;

		public double GripAngle(DockShape shape) => shape == DockShape.Column ? 90 : 0;

		public string GripHint(string? title) => $"{title}: drag to move, right-click for more";
	}
}
