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
	/// The backdrop behind the map (Settings → Appearance → Backdrop), declared ONCE in MainWindow.xaml's
	/// RootGrid.Resources and attached to the window for its whole life. Mica, Mica Alt or Acrylic that STAYS ON while the
	/// window is inactive, switched IN PLACE.
	/// </summary>
	/// <remarks>
	/// ⚠️ WHY NOT WinUI's MicaBackdrop / DesktopAcrylicBackdrop: those follow Windows' rule that an inactive window shows a
	/// plain solid colour instead. This backdrop is the map's WATER, and Settings (where it is picked) is its own window, so
	/// the water went solid the moment the picker was used. Here the configuration always says "input active"; only the
	/// light or dark follows the window (the DRAWN theme, from RootGrid's RequestedTheme).
	/// ⚠️ NO TEARDOWN WHILE THE WINDOW LIVES: swapping Window.SystemBackdrop between instances, and then disposing one
	/// controller and making another, both left the window solid until a restart (2026-12-04/05). So each controller is made
	/// once and kept until the window goes: Mica and Mica Alt are one MicaController whose Kind changes; Acrylic moves the
	/// window from the Mica controller to its own (remove, then add) without disposing either. "None" is not a detach: the
	/// window covers the backdrop with RootGrid's solid ground (MainWindow.Theme.cs).
	/// Windows' Transparency effects setting still wins: with it off, every material is a solid colour.
	/// </remarks>
	public sealed partial class WaterBackdrop : SystemBackdrop
	{
		private MicaController? _mica;
		private DesktopAcrylicController? _acrylic;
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
			_mica?.Dispose();
			_mica = null;
			_acrylic?.Dispose();
			_acrylic = null;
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

		// Puts the current material on the window. The controller that draws it is made the first time it is needed and
		// kept; the window only moves between the two controllers, never losing one to Dispose.
		private void Show(ICompositionSupportsSystemBackdrop target)
		{
			ISystemBackdropControllerWithTargets wanted;
			if (_material == WaterBackdropMaterial.Acrylic)
			{
				wanted = _acrylic ??= Configured(new DesktopAcrylicController());
			}
			else
			{
				_mica ??= Configured(new MicaController());
				_mica.Kind = _material == WaterBackdropMaterial.MicaAlt ? MicaKind.BaseAlt : MicaKind.Base;
				wanted = _mica;
			}
			if (ReferenceEquals(_active, wanted)) { return; }

			_active?.RemoveSystemBackdropTarget(target);
			var added = wanted.AddSystemBackdropTarget(target);
			_active = wanted;
			// In VS's Output window on an F5 run: false here means Windows refused the material for this window.
			Debug.WriteLine($"WaterBackdrop: {_material} on the window = {added}");
		}

		private T Configured<T>(T controller) where T : ISystemBackdropControllerWithTargets
		{
			if (_configuration is not null) { controller.SetSystemBackdropConfiguration(_configuration); }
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
