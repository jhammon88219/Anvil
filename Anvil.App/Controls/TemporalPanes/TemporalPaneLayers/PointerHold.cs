using System;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Input;

namespace Anvil.Controls.TemporalPanes.TemporalPaneLayers
{
	/// <summary>
	/// Whether the pointer is on an element, or pressed on it and not let go yet: a slider keeps its grown look while it is dragged, wherever
	/// the pointer goes. The presses are heard even when the element has handled them, as a Slider does.
	/// </summary>
	internal sealed class PointerHold
	{
		private readonly FrameworkElement _element;
		private bool _over, _held;

		public PointerHold(FrameworkElement element)
		{
			_element = element;
			element.PointerEntered += (_, _) => Set(true, _held);
			element.PointerExited += (_, _) => Set(false, _held);
			element.AddHandler(UIElement.PointerPressedEvent, new PointerEventHandler((_, _) => Set(_over, true)), true);
			element.AddHandler(UIElement.PointerReleasedEvent, new PointerEventHandler((_, e) => Set(IsOver(e), false)), true);
			element.AddHandler(UIElement.PointerCanceledEvent, new PointerEventHandler((_, _) => Set(false, false)), true);
			element.AddHandler(UIElement.PointerCaptureLostEvent, new PointerEventHandler((_, e) => Set(IsOver(e), false)), true);
			element.Unloaded += (_, _) => Set(false, false);
		}

		/// <summary>The pointer is on it, or holds it.</summary>
		public bool IsOn => _over || _held;

		/// <summary><see cref="IsOn"/> changed.</summary>
		public event EventHandler? Changed;

		private bool IsOver(PointerRoutedEventArgs e)
		{
			var at = e.GetCurrentPoint(_element).Position;
			return at.X >= 0 && at.Y >= 0 && at.X < _element.ActualWidth && at.Y < _element.ActualHeight;
		}

		private void Set(bool over, bool held)
		{
			var was = IsOn;
			_over = over;
			_held = held;
			if (IsOn != was) { Changed?.Invoke(this, EventArgs.Empty); }
		}
	}
}
