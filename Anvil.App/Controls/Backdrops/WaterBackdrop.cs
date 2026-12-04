using Microsoft.UI.Composition;
using Microsoft.UI.Composition.SystemBackdrops;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;

namespace Anvil.Controls.Backdrops
{
	/// <summary>Which Windows material a <see cref="WaterBackdrop"/> draws.</summary>
	public enum WaterBackdropMaterial { Mica, MicaAlt, Acrylic }

	/// <summary>
	/// The backdrop behind the map (Settings → Appearance → Backdrop), declared in MainWindow.xaml's RootGrid.Resources.
	/// Mica, Mica Alt or Acrylic that STAYS ON while the window is inactive.
	/// </summary>
	/// <remarks>
	/// ⚠️ WHY NOT WinUI's MicaBackdrop / DesktopAcrylicBackdrop: those follow Windows' rule that an inactive window shows a
	/// plain solid colour instead. This backdrop is the map's WATER, and Settings (where it is picked) is its own window, so
	/// the water went solid the moment the picker was used. Here the configuration always says "input active"; only the
	/// light or dark follows the window (the DRAWN theme, from RootGrid's RequestedTheme).
	/// Windows' Transparency effects setting still wins: with it off, every material is a solid colour.
	/// </remarks>
	public sealed partial class WaterBackdrop : SystemBackdrop
	{
		private ISystemBackdropControllerWithTargets? _controller;
		private SystemBackdropConfiguration? _configuration;

		public WaterBackdropMaterial Material { get; set; }

		protected override void OnTargetConnected(ICompositionSupportsSystemBackdrop connectedTarget, XamlRoot xamlRoot)
		{
			base.OnTargetConnected(connectedTarget, xamlRoot);
			_configuration = new SystemBackdropConfiguration { IsInputActive = true, Theme = ThemeOf(xamlRoot) };
			_controller = Material == WaterBackdropMaterial.Acrylic
				? new DesktopAcrylicController()
				: new MicaController { Kind = Material == WaterBackdropMaterial.MicaAlt ? MicaKind.BaseAlt : MicaKind.Base };
			_controller.SetSystemBackdropConfiguration(_configuration);
			_controller.AddSystemBackdropTarget(connectedTarget);
		}

		protected override void OnTargetDisconnected(ICompositionSupportsSystemBackdrop disconnectedTarget)
		{
			base.OnTargetDisconnected(disconnectedTarget);
			if (_controller is null) { return; }
			_controller.RemoveSystemBackdropTarget(disconnectedTarget);
			_controller.Dispose();
			_controller = null;
			_configuration = null;
		}

		// Something in the window's default configuration changed (its light or dark, its activation): follow the light or
		// dark, never the activation.
		// ⚠️ Read the theme from the window's content, NOT GetDefaultSystemBackdropConfiguration: called from here it throws
		// ArgumentException "target" (seen 2026-12-04, opening Settings → Appearance).
		protected override void OnDefaultSystemBackdropConfigurationChanged(ICompositionSupportsSystemBackdrop target, XamlRoot xamlRoot)
		{
			if (_configuration is not null)
			{
				_configuration.Theme = ThemeOf(xamlRoot);
			}
		}

		// The window content's ACTUAL light or dark: RootGrid's RequestedTheme, which is the DRAWN theme.
		private static SystemBackdropTheme ThemeOf(XamlRoot? xamlRoot) =>
			(xamlRoot?.Content as FrameworkElement)?.ActualTheme switch
			{
				ElementTheme.Dark => SystemBackdropTheme.Dark,
				ElementTheme.Light => SystemBackdropTheme.Light,
				_ => SystemBackdropTheme.Default,
			};
	}
}
