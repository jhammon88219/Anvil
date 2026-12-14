using System;
using System.Linq;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Anvil.Controls.Primitives;
using Anvil.ViewModels;

namespace Anvil.Controls.Windows
{
	/// <summary>
	/// The Debug-only Dev Tools window's content (see the XAML header): hosts <see cref="Composites.DevSettingsTab"/> and
	/// passes its sweep report on to MainWindow.
	/// </summary>
	public sealed partial class DevToolsWindow : UserControl
	{
		public DevToolsWindow()
		{
			InitializeComponent();
		}

		/// <summary>The coordinator view model; set by MainWindow.</summary>
		public MapViewModel ViewModel
		{
			get => (MapViewModel)GetValue(ViewModelProperty);
			set => SetValue(ViewModelProperty, value);
		}

		public static readonly DependencyProperty ViewModelProperty =
			DependencyProperty.Register(nameof(ViewModel), typeof(MapViewModel), typeof(DevToolsWindow), new PropertyMetadata(null));

		/// <summary>The site-sweep engine (null in Release, where this window is never registered).</summary>
		public SiteSweepViewModel? SweepVm
		{
			get => (SiteSweepViewModel?)GetValue(SweepVmProperty);
			set => SetValue(SweepVmProperty, value);
		}

		public static readonly DependencyProperty SweepVmProperty =
			DependencyProperty.Register(nameof(SweepVm), typeof(SiteSweepViewModel), typeof(DevToolsWindow), new PropertyMetadata(null));

		/// <summary>The load-time seeding run (null in Release).</summary>
		public LoadTimeSeedingViewModel? SeedVm
		{
			get => (LoadTimeSeedingViewModel?)GetValue(SeedVmProperty);
			set => SetValue(SeedVmProperty, value);
		}

		public static readonly DependencyProperty SeedVmProperty =
			DependencyProperty.Register(nameof(SeedVm), typeof(LoadTimeSeedingViewModel), typeof(DevToolsWindow), new PropertyMetadata(null));

		/// <summary>Raised when the tools ask to show a finished site-sweep report.</summary>
		public event EventHandler<SweepReport>? SweepReportRequested;

		private bool _wired;

		// Loaded can repeat per instance; wire once. Section open/closed is persisted under the SAME keys the Settings
		// page used ("settings/dev/<header>"), so what was open there stays open here.
		private void OnDevSettingsTabLoaded(object sender, RoutedEventArgs e)
		{
			if (_wired || sender is not Composites.DevSettingsTab tab || ViewModel is null) return;
			_wired = true;
			if (tab.Content is Panel root)
			{
				SettingsExpander.PersistExpansion(root.Children.OfType<SettingsExpander>(), "settings/dev",
					ViewModel.IsSectionExpanded, ViewModel.SetSectionExpanded);
			}
			tab.SweepReportRequested += (_, report) => SweepReportRequested?.Invoke(this, report);
		}
	}
}
