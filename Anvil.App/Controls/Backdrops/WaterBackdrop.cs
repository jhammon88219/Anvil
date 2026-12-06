using Microsoft.UI.Composition;
using Microsoft.UI.Composition.SystemBackdrops;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;

namespace Anvil.Controls.Backdrops
{
	/// <summary>Which Windows material a <see cref="WaterBackdrop"/> draws.</summary>
	public enum WaterBackdropMaterial { Mica, MicaAlt, Acrylic }

	/// <summary>
	/// The backdrop behind the map (Settings → Appearance → Backdrop), declared ONCE in MainWindow.xaml's
	/// RootGrid.Resources. Mica, Mica Alt or Acrylic that STAYS ON while the window is inactive, switched IN PLACE.
	/// </summary>
	/// <remarks>
	/// ⚠️ WHY NOT WinUI's MicaBackdrop / DesktopAcrylicBackdrop: those follow Windows' rule that an inactive window shows a
	/// plain solid colour instead. This backdrop is the map's WATER, and Settings (where it is picked) is its own window, so
	/// the water went solid the moment the picker was used. Here the configuration always says "input active"; only the
	/// light or dark follows the window (the DRAWN theme, from RootGrid's RequestedTheme).
	/// ⚠️ ONE INSTANCE, the material changed in place (<see cref="Material"/>): swapping Window.SystemBackdrop between
	/// instances left the window solid until a restart (2026-12-04) — the old instance's controller, torn down as the new
	/// one attached, took the window's backdrop with it. Here the old controller always goes before the new one comes.
	/// Windows' Transparency effects setting still wins: with it off, every material is a solid colour.
	/// </remarks>
	public sealed partial class WaterBackdrop : SystemBackdrop
	{
		private ISystemBackdropControllerWithTargets? _controller;
		private SystemBackdropConfiguration? _configuration;
		private ICompositionSupportsSystemBackdrop? _target;
		private WaterBackdropMaterial _material;

		/// <summary>The material drawn. Changing it while attached swaps the material on the window at once.</summary>
		public WaterBackdropMaterial Material
		{
			get => _material;
			set
			{
				if (_material == value) { return; }
				_material = value;
				if (_target is { } target)
				{
					StopController(target);
					StartController(target);
				}
			}
		}

		protected override void OnTargetConnected(ICompositionSupportsSystemBackdrop connectedTarget, XamlRoot xamlRoot)
		{
			base.OnTargetConnected(connectedTarget, xamlRoot);
			_target = connectedTarget;
			_configuration = new SystemBackdropConfiguration { IsInputActive = true, Theme = ThemeOf(xamlRoot) };
			StartController(connectedTarget);
		}

		protected override void OnTargetDisconnected(ICompositionSupportsSystemBackdrop disconnectedTarget)
		{
			base.OnTargetDisconnected(disconnectedTarget);
			StopController(disconnectedTarget);
			_target = null;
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

		private void StartController(ICompositionSupportsSystemBackdrop target)
		{
			_controller = _material == WaterBackdropMaterial.Acrylic
				? new DesktopAcrylicController()
				: new MicaController { Kind = _material == WaterBackdropMaterial.MicaAlt ? MicaKind.BaseAlt : MicaKind.Base };
			if (_configuration is not null) { _controller.SetSystemBackdropConfiguration(_configuration); }
			_controller.AddSystemBackdropTarget(target);
		}

		private void StopController(ICompositionSupportsSystemBackdrop target)
		{
			if (_controller is null) { return; }
			_controller.RemoveSystemBackdropTarget(target);
			_controller.Dispose();
			_controller = null;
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
