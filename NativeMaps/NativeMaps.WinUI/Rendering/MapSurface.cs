using System.Numerics;
using System.Runtime.InteropServices;
using Microsoft.UI.Composition;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Hosting;
using Vortice.Direct3D11;
using Vortice.Mathematics;
using Vortice.WinUI.Composition;
using Microsoft.Graphics.DirectX;

namespace NativeMaps.WinUI.Rendering
{
	/// <summary>
	/// Where the finished map goes on screen: a compositor drawing surface on a visual inside a host element of the view.
	/// Each frame, <see cref="MapRenderer"/> copies its finished picture into this surface.
	/// </summary>
	/// <remarks>
	/// Important: WHY NOT A SWAPCHAINPANEL (2026-12-06). A SwapChainPanel is "external content": Windows draws it outside
	/// the compositor, below a hole cut in the window's picture, and Microsoft's docs say it does not support transparency.
	/// A see-through map over a system backdrop (Anvil's water) worked only by the order things were made in: a backdrop
	/// shown or changed under the swap chain later drew solid black. A drawing surface is the compositor's own content,
	/// like any XAML element, so whatever is behind it shows through its transparent pixels at any time.
	/// The surface is drawn at the screen's real pixel size and the visual shown at that size in device-independent
	/// pixels, so one surface pixel lands on one screen pixel.
	/// </remarks>
	internal sealed class MapSurface : IDisposable
	{
		private readonly UIElement _host;
		private readonly CompositionGraphicsDevice _graphicsDevice;
		private readonly CompositionDrawingSurface _surface;
		private readonly ICompositionDrawingSurfaceInterop _surfaceInterop;
		private readonly CompositionSurfaceBrush _brush;
		private readonly SpriteVisual _visual;
		private int _pixelWidth = 1;
		private int _pixelHeight = 1;

		/// <param name="host">The element the map's visual is attached to; the visual draws over the element's own content.</param>
		/// <param name="device">The renderer's Direct3D device. The compositor uses it too, so it must be multithread protected.</param>
		public MapSurface(UIElement host, ID3D11Device device)
		{
			_host = host;
			var compositor = ElementCompositionPreview.GetElementVisual(host).Compositor;
			using (var compositorInterop = new ICompositorInterop(QueryInterface(compositor, typeof(ICompositorInterop).GUID)))
			{
				compositorInterop.CreateGraphicsDevice(device, out var graphicsDevice).CheckError();
				_graphicsDevice = graphicsDevice
					?? throw new InvalidOperationException("The compositor gave no graphics device for the map's Direct3D device.");
			}
			_surface = _graphicsDevice.CreateDrawingSurface(new Windows.Foundation.Size(_pixelWidth, _pixelHeight),
				DirectXPixelFormat.B8G8R8A8UIntNormalized, DirectXAlphaMode.Premultiplied);
			_surfaceInterop = new ICompositionDrawingSurfaceInterop(
				QueryInterface(_surface, typeof(ICompositionDrawingSurfaceInterop).GUID));
			_brush = compositor.CreateSurfaceBrush(_surface);
			_brush.Stretch = CompositionStretch.Fill;
			// One surface pixel per screen pixel (see the remarks), so no blending between neighbours is wanted.
			_brush.BitmapInterpolationMode = CompositionBitmapInterpolationMode.NearestNeighbor;
			_visual = compositor.CreateSpriteVisual();
			_visual.Brush = _brush;
			// Code, not XAML, by necessity: XAML has no element that shows a compositor surface drawn by Direct3D, so the
			// visual is attached to a host element declared in MapView.xaml.
			ElementCompositionPreview.SetElementChildVisual(host, _visual);
		}

		/// <summary>
		/// Matches the surface to the view: <paramref name="pixelWidth"/> by <paramref name="pixelHeight"/> physical pixels,
		/// shown at that size divided by <paramref name="pixelsPerDip"/> so it lines up with the screen's pixels.
		/// </summary>
		public void Resize(int pixelWidth, int pixelHeight, double pixelsPerDip)
		{
			pixelWidth = Math.Max(1, pixelWidth);
			pixelHeight = Math.Max(1, pixelHeight);
			if (pixelWidth != _pixelWidth || pixelHeight != _pixelHeight)
			{
				// Important: the surface's own Resize, NOT ICompositionDrawingSurfaceInterop.Resize. Vortice (3.8.3) declares
				// that one with a size of two floats where Windows expects two whole numbers, so 1920 arrived as a garbage
				// value and Windows refused it (E_INVALIDARG, 2026-12-06).
				_surface.Resize(new Windows.Graphics.SizeInt32(pixelWidth, pixelHeight));
				_pixelWidth = pixelWidth;
				_pixelHeight = pixelHeight;
			}
			_visual.Size = new Vector2((float)(pixelWidth / pixelsPerDip), (float)(pixelHeight / pixelsPerDip));
		}

		/// <summary>
		/// Copies <paramref name="frame"/> (a finished, single-sampled picture the size of the surface) into the surface.
		/// Returns false when the surface could not be opened for drawing, which happens when the GPU was reset; the frame
		/// is then skipped.
		/// </summary>
		public bool Draw(ID3D11DeviceContext context, ID3D11Texture2D frame)
		{
			// The whole surface each time: what it held before is not kept between draws.
			// Important: keep the corner at 0, 0. Vortice's RectI holds x, y, width, height, but Windows reads the same four
			// numbers as left, top, right, bottom; the two only agree when the rectangle starts at 0, 0.
			var whole = new RectI(0, 0, _pixelWidth, _pixelHeight);
			ID3D11Texture2D texture;
			Int2 offset;
			try
			{
				texture = _surfaceInterop.BeginDraw<ID3D11Texture2D>(in whole, out offset);
			}
			catch (SharpGen.Runtime.SharpGenException)
			{
				// Microsoft's rule: when BeginDraw fails, skip the frame and do not call EndDraw.
				return false;
			}
			// The texture handed out may be a part of a larger one: the surface's pixels start at the offset.
			using (texture)
				context.CopySubresourceRegion(texture, 0, (uint)offset.X, (uint)offset.Y, 0, frame, 0);
			_surfaceInterop.EndDraw().CheckError();
			return true;
		}

		public void Dispose()
		{
			ElementCompositionPreview.SetElementChildVisual(_host, null);
			_visual.Dispose();
			_brush.Dispose();
			_surfaceInterop.Dispose();
			_surface.Dispose();
			_graphicsDevice.Dispose();
		}

		// The native interface behind a WinRT object, for the interop calls XAML and the projections do not offer. The
		// caller owns the returned reference.
		private static IntPtr QueryInterface<T>(T winrtObject, Guid iid) where T : class
		{
			var unknown = WinRT.MarshalInspectable<T>.FromManaged(winrtObject);
			try
			{
				Marshal.ThrowExceptionForHR(Marshal.QueryInterface(unknown, iid, out var native));
				return native;
			}
			finally
			{
				Marshal.Release(unknown);
			}
		}
	}
}
