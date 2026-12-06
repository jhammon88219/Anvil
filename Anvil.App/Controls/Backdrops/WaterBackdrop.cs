using System.Collections.Generic;
using System.Diagnostics;
using Microsoft.UI.Composition;
using Microsoft.UI.Composition.SystemBackdrops;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;

namespace Anvil.Controls.Backdrops
{
	/// <summary>Which Windows material a <see cref="WaterBackdrop"/> draws.</summary>
	public enum WaterBackdropMaterial { Mica, MicaAlt, Acrylic }

	/// <summary>
	/// The backdrop behind the map (Settings, Appearance, Backdrop), declared ONCE in MainWindow.xaml's RootGrid.Resources
	/// and attached to the window for its whole life. Mica, Mica Alt or Acrylic that STAYS ON while the window is inactive,
	/// switched IN PLACE.
	/// </summary>
	/// <remarks>
	/// Important: WHY NOT WinUI's MicaBackdrop / DesktopAcrylicBackdrop. Those follow Windows' rule that an inactive window
	/// shows a plain solid colour instead. This backdrop is the map's WATER, and Settings (where it is picked) is its own
	/// window, so the water went solid the moment the picker was used. Here the configuration always says "input active";
	/// only the light or dark follows the window (the DRAWN theme, from RootGrid's RequestedTheme).
	/// Important: ONE CONTROLLER PER MATERIAL, each made once, fully set up (its Mica kind, its configuration) BEFORE it
	/// first gets the window, and kept until the window goes. A switch only moves the window from one controller to
	/// another. Each of these left the window solid until a restart (2026-12-04 and 05): swapping Window.SystemBackdrop
	/// between instances, disposing a controller and making a new one, and changing a live MicaController's Kind (Mica to
	/// Mica Alt). Moving the window to a controller that was not disposed is the switch that held.
	/// "None" is not a detach: the window covers the backdrop with RootGrid's solid ground (MainWindow.Theme.cs).
	/// Windows' Transparency effects setting (and Energy saver) still win: with them, every material is a solid colour.
	/// Mica and Mica Alt never show the wallpaper's picture, only colour taken from it; Acrylic shows the blurred desktop.
	/// Every switch and every change in how Windows draws the material is written to VS's Output window (Debug only).
	/// </remarks>
	public sealed partial class WaterBackdrop : SystemBackdrop
	{
		private readonly Dictionary<WaterBackdropMaterial, ISystemBackdropControllerWithTargets> _controllers = new();
		private ISystemBackdropControllerWithTargets? _active;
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
				if (_target is { } target) { Show(target); }
			}
		}

		protected override void OnTargetConnected(ICompositionSupportsSystemBackdrop connectedTarget, XamlRoot xamlRoot)
		{
			base.OnTargetConnected(connectedTarget, xamlRoot);
			_target = connectedTarget;
			_configuration = new SystemBackdropConfiguration { IsInputActive = true, Theme = ThemeOf(xamlRoot) };
			Show(connectedTarget);
		}

		// The window is going: now, and only now, the controllers are let go.
		protected override void OnTargetDisconnected(ICompositionSupportsSystemBackdrop disconnectedTarget)
		{
			base.OnTargetDisconnected(disconnectedTarget);
			_active?.RemoveSystemBackdropTarget(disconnectedTarget);
			_active = null;
			foreach (var controller in _controllers.Values) { controller.Dispose(); }
			_controllers.Clear();
			_target = null;
			_configuration = null;
		}

		// Something in the window's default configuration changed (its light or dark, its activation): follow the light or
		// dark, never the activation.
		// Important: read the theme from the window's content, NOT GetDefaultSystemBackdropConfiguration: called from here
		// it throws ArgumentException "target" (seen 2026-12-04, opening Settings, Appearance).
		protected override void OnDefaultSystemBackdropConfigurationChanged(ICompositionSupportsSystemBackdrop target, XamlRoot xamlRoot)
		{
			if (_configuration is not null)
			{
				_configuration.Theme = ThemeOf(xamlRoot);
			}
		}

		// Puts the current material on the window: off the controller that has it, onto the material's own.
		private void Show(ICompositionSupportsSystemBackdrop target)
		{
			if (!_controllers.TryGetValue(_material, out var wanted))
			{
				wanted = Create(_material);
				_controllers[_material] = wanted;
			}
			if (ReferenceEquals(_active, wanted)) { return; }

			_active?.RemoveSystemBackdropTarget(target);
			var added = wanted.AddSystemBackdropTarget(target);
			_active = wanted;
			// "added False" means Windows refused the material for this window; "Fallback" means it draws a plain colour.
			Debug.WriteLine($"WaterBackdrop: {_material} put on the window (added {added}), Windows draws it {wanted.State}");
		}

		// Everything about a controller is set before it first gets the window, and never changed after.
		private ISystemBackdropControllerWithTargets Create(WaterBackdropMaterial material)
		{
			ISystemBackdropControllerWithTargets controller = material == WaterBackdropMaterial.Acrylic
				? new DesktopAcrylicController()
				: new MicaController { Kind = material == WaterBackdropMaterial.MicaAlt ? MicaKind.BaseAlt : MicaKind.Base };
			if (_configuration is not null) { controller.SetSystemBackdropConfiguration(_configuration); }
			controller.StateChanged += (sender, _) =>
				Debug.WriteLine($"WaterBackdrop: Windows now draws {material} {sender.State}");
			return controller;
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
