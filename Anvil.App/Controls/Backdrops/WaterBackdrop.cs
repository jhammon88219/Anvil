using System;
using System.Collections.Generic;
using Microsoft.UI.Composition;
using Microsoft.UI.Composition.SystemBackdrops;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;

namespace Anvil.Controls.Backdrops
{
	/// <summary>Which Windows material a <see cref="WaterBackdrop"/> draws.</summary>
	public enum WaterBackdropMaterial { Mica, MicaAlt, Acrylic }

	/// <summary>
	/// One Windows material behind the map, drawn as if the window were always active. Each element in
	/// <see cref="WaterBackdropHost"/> declares one with its <see cref="Material"/> fixed in XAML; the host builds that
	/// element the first time its material is picked and keeps it, so this backdrop is shown once and never changed.
	/// </summary>
	/// <remarks>
	/// Important: WHY NOT WinUI's MicaBackdrop / DesktopAcrylicBackdrop. Those follow Windows' rule that an inactive window
	/// shows a plain solid colour instead. This backdrop is the map's WATER, and Settings (where it is picked) is its own
	/// window, so the water went solid the moment the picker was used. Here the configuration always says "input active";
	/// only the light or dark follows the window (the DRAWN theme, from RootGrid's RequestedTheme).
	/// Important: ONE MATERIAL, ONE TARGET, ONE CONTROLLER for the instance's life: the controller is made when the element
	/// is built and closed when the window closes, in the order WinUI's own MicaBackdrop uses. Nothing here moves a target
	/// between controllers or changes a live controller; on the window's backdrop slot every such change left the water
	/// solid (WaterBackdropHost says why).
	/// Important: EVERY TARGET IS KEPT UNTIL THE APP EXITS (<see cref="TargetsKeptUntilExit"/>). A SystemBackdropElement
	/// never closes its backdrop link: after OnTargetDisconnected it only lets go of it, so the last reference left is the
	/// .NET wrapper made for the target here, and the garbage collector releases that on its own thread. Windows then
	/// destroys the link away from the UI thread and stops the app (2026-12-05: a fail-fast in Microsoft.UI.Input.dll half
	/// a second after an element was removed, Windows App SDK runtime 2.7.0). WinUI's own backdrops are C++ and hold no
	/// such wrapper. WaterBackdropHost never removes an element, so this keeps at most three small objects.
	/// Windows' Transparency effects setting (and Energy saver) still win: with them, every material is a solid colour.
	/// Mica and Mica Alt never show the wallpaper's picture, only colour taken from it; Acrylic shows the blurred desktop.
	/// </remarks>
	public sealed partial class WaterBackdrop : SystemBackdrop
	{
		// Held for the life of the process so the garbage collector never releases a target on its own thread (see the
		// remarks). Only touched on the UI thread.
		private static readonly List<ICompositionSupportsSystemBackdrop> TargetsKeptUntilExit = new();

		private ISystemBackdropControllerWithTargets? _controller;
		private SystemBackdropConfiguration? _configuration;

		/// <summary>
		/// DIAGNOSIS (2026-12-05, backdrop switching): one plain line when a material is put on or taken off its element,
		/// and when Windows changes how it draws it. MainWindow writes them to the app log. Remove once switching is fixed.
		/// </summary>
		public static event Action<string>? Reported;

		/// <summary>The material drawn. Set in XAML; read when the backdrop is shown, never changed while it is.</summary>
		public WaterBackdropMaterial Material { get; set; }

		/// <summary>
		/// How Windows draws the material now (Active, Fallback = a plain colour, HighContrast), hidden or not; null before
		/// its element is built.
		/// </summary>
		public SystemBackdropState? State => _controller?.State;

		protected override void OnTargetConnected(ICompositionSupportsSystemBackdrop connectedTarget, XamlRoot xamlRoot)
		{
			base.OnTargetConnected(connectedTarget, xamlRoot);
			if (!TargetsKeptUntilExit.Contains(connectedTarget)) { TargetsKeptUntilExit.Add(connectedTarget); }
			// One target per instance: every element in WaterBackdropHost has its own WaterBackdrop.
			if (_controller is not null) { return; }

			var material = Material;
			ISystemBackdropControllerWithTargets controller = material == WaterBackdropMaterial.Acrylic
				? new DesktopAcrylicController()
				: new MicaController { Kind = material == WaterBackdropMaterial.MicaAlt ? MicaKind.BaseAlt : MicaKind.Base };
			controller.StateChanged += (sender, _) => Reported?.Invoke($"Windows now draws {material} {sender.State}");
			// WinUI's own order (MicaBackdrop.cpp): the target first, then the configuration.
			var added = controller.AddSystemBackdropTarget(connectedTarget);
			var configuration = new SystemBackdropConfiguration { IsInputActive = true, Theme = ThemeOf(xamlRoot) };
			controller.SetSystemBackdropConfiguration(configuration);
			_controller = controller;
			_configuration = configuration;
			Reported?.Invoke(
				$"{material} put on a new {connectedTarget.GetType().Name} (added {added}), Windows draws it {controller.State}");
		}

		// The element is going (only when the window closes; the host never removes one): the controller goes with it, on
		// the UI thread, while the target stays in TargetsKeptUntilExit.
		protected override void OnTargetDisconnected(ICompositionSupportsSystemBackdrop disconnectedTarget)
		{
			base.OnTargetDisconnected(disconnectedTarget);
			if (_controller is not { } controller) { return; }
			controller.RemoveSystemBackdropTarget(disconnectedTarget);
			controller.Dispose();
			_controller = null;
			_configuration = null;
			Reported?.Invoke($"{Material} taken off its element");
		}

		// Something in the window's default configuration changed (its light or dark, its activation): follow the light or
		// dark, never the activation.
		// Important: read the theme from the window's content, NOT GetDefaultSystemBackdropConfiguration: called from here
		// it throws ArgumentException "target" (seen 2026-12-04, opening Settings, Appearance).
		protected override void OnDefaultSystemBackdropConfigurationChanged(ICompositionSupportsSystemBackdrop target, XamlRoot xamlRoot)
		{
			if (_configuration is not null) { _configuration.Theme = ThemeOf(xamlRoot); }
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
