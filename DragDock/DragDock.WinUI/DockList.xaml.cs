using System.ComponentModel;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Windows.Foundation;

namespace DragDock.WinUI
{
	/// <summary>The list of everything there is to go to (see the XAML header). It only shows and steps; <see cref="DockKeys"/> goes there.</summary>
	internal sealed partial class DockList : UserControl
	{
		// Between the group and the title, logical px.
		private const double GroupGap = 8;

		private IReadOnlyList<DockListRow> _rows = [];
		private int _picked;

		public DockList()
		{
			InitializeComponent();
		}

		/// <summary>A row was clicked.</summary>
		internal event EventHandler<DockListRow>? Clicked;

		internal DockListRow Picked => _rows[_picked];

		/// <summary>Shows these rows, at least one, with one of them picked.</summary>
		internal void Show(IReadOnlyList<DockListRow> rows, int picked)
		{
			DockListGroups.Text = string.Join('\n', rows.Select(r => r.Group).Distinct());
			DockListGroups.Height = double.NaN;
			DockListGroups.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
			var width = rows.All(r => r.Group.Length == 0) ? 0 : Math.Ceiling(DockListGroups.DesiredSize.Width) + GroupGap;
			DockListGroups.Height = 0;
			foreach (var row in rows) row.GroupWidth = width;

			_rows = rows;
			DockListRows.ItemsSource = rows;
			Pick(picked);
		}

		/// <summary>Picks the next row, or the one before for -1. It goes round.</summary>
		internal void Step(int by) => Pick((_picked + by + _rows.Count) % _rows.Count);

		private void Pick(int index)
		{
			if (_picked < _rows.Count) Picked.IsPicked = false;
			_picked = index;
			Picked.IsPicked = true;
			DockListPickedName.Text = Picked.FullName;
			// The keys never move the focus, so a screen reader is told.
			FrameworkElementAutomationPeer.FromElement(DockListPickedName)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
			BringPickedIntoView();
		}

		/// <summary>Scrolls to the picked row, when not all of them fit. Called again once the list has been laid out: before that there are no
		/// rows to scroll to.</summary>
		internal void BringPickedIntoView() =>
			(DockListRows.ContainerFromIndex(_picked) as UIElement)?.StartBringIntoView(new BringIntoViewOptions { AnimationDesired = false });

		private void OnRowClick(object sender, RoutedEventArgs e)
		{
			if ((sender as FrameworkElement)?.DataContext is DockListRow row) Clicked?.Invoke(this, row);
		}
	}

	/// <summary>One row of the list: an item, or the app's background. Made each time the list opens.</summary>
	internal sealed partial class DockListRow : INotifyPropertyChanged
	{
		private bool _isPicked;

		/// <param name="item">The item, or null for the background.</param>
		/// <param name="backgroundTitle">What the background is called.</param>
		/// <param name="behindTab">What it says of an item with another tab in front.</param>
		internal DockListRow(DockItem? item, string backgroundTitle, string behindTab)
		{
			Item = item;
			Title = item?.Title ?? backgroundTitle;
			BehindTab = behindTab;
			IsBehindTab = item is not null && item.Layout.GroupOf(item).Front != item;
		}

		public event PropertyChangedEventHandler? PropertyChanged;

		public DockItem? Item { get; }

		public string Group => Item?.Group ?? "";

		public string Title { get; }

		public string FullName => $"{Group} {Title}".Trim();

		/// <summary>Another tab is in front of it.</summary>
		public bool IsBehindTab { get; }

		/// <summary>The words for that.</summary>
		public string BehindTab { get; }

		/// <summary>The same for every row, so that the titles line up. Set before the rows show.</summary>
		public double GroupWidth { get; set; }

		public bool IsPicked
		{
			get => _isPicked;
			set
			{
				if (_isPicked == value) return;
				_isPicked = value;
				PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsPicked)));
			}
		}

		// -- x:Bind helper --

		public Visibility ShownWhen(bool on) => on ? Visibility.Visible : Visibility.Collapsed;
	}
}
