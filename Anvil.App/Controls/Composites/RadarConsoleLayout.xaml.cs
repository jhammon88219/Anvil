using System;
using Anvil.Models;
using DragDock;
using DragDock.WinUI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Anvil.Controls.Composites
{
	/// <summary>
	/// Puts the parts of a console where they go for the size of its section (see the XAML header). <see cref="RadarControls"/> and
	/// <see cref="ModelConsole"/> fill the slots.
	/// </summary>
	public sealed partial class RadarConsoleLayout : UserControl
	{
		private DockSlot? _slot;

		public RadarConsoleLayout()
		{
			InitializeComponent();
			// In code because XAML's own size trigger looks at the whole window, and this follows its section.
			SizeChanged += (_, _) => ShowShape();
			Loaded += (_, _) => Follow(DockSlot.Of(this));
			Unloaded += (_, _) => Follow(null);
		}

		// The section it is in says whether it has a title row or a grip.
		private void Follow(DockSlot? slot)
		{
			if (_slot is not null) _slot.ShapeChanged -= OnShapeChanged;
			_slot = slot;
			if (slot is null) return;
			slot.ShapeChanged += OnShapeChanged;
			ShowShape();
		}

		private void OnShapeChanged(object? sender, EventArgs e) => ShowShape();

		private void ShowShape()
		{
			if (ActualWidth <= 0 || ActualHeight <= 0) return; // the other console is on screen
			bool isStrip = _slot?.Shape == DockShape.Strip;
			VisualStateManager.GoToState(this, isStrip ? "BesideAGrip" : "UnderATitle", false);
			VisualStateManager.GoToState(this, RadarConsoleShapes.For(ActualWidth, ActualHeight, isStrip).ToString(), false);
		}

		/// <summary>What is playing: the scan line, or the model and its run.</summary>
		public object? Facts { get => GetValue(FactsProperty); set => SetValue(FactsProperty, value); }
		public static readonly DependencyProperty FactsProperty = Slot(nameof(Facts));

		/// <summary>How long ago (or ahead) the frame on screen is.</summary>
		public object? Age { get => GetValue(AgeProperty); set => SetValue(AgeProperty, value); }
		public static readonly DependencyProperty AgeProperty = Slot(nameof(Age));

		/// <summary>The time of the frame on screen.</summary>
		public object? Time { get => GetValue(TimeProperty); set => SetValue(TimeProperty, value); }
		public static readonly DependencyProperty TimeProperty = Slot(nameof(Time));

		/// <summary>The loop's frames, to drag along. It gets its width from here.</summary>
		public object? Scrubber { get => GetValue(ScrubberProperty); set => SetValue(ScrubberProperty, value); }
		public static readonly DependencyProperty ScrubberProperty = Slot(nameof(Scrubber));

		/// <summary>One frame back, 28 wide. The least line leaves it out.</summary>
		public object? Previous { get => GetValue(PreviousProperty); set => SetValue(PreviousProperty, value); }
		public static readonly DependencyProperty PreviousProperty = Slot(nameof(Previous));

		/// <summary>Play and stop, 32 wide. Always there.</summary>
		public object? Play { get => GetValue(PlayProperty); set => SetValue(PlayProperty, value); }
		public static readonly DependencyProperty PlayProperty = Slot(nameof(Play));

		/// <summary>One frame on, 28 wide. The least line leaves it out.</summary>
		public object? Next { get => GetValue(NextProperty); set => SetValue(NextProperty, value); }
		public static readonly DependencyProperty NextProperty = Slot(nameof(Next));

		/// <summary>Which frame of how many. Its own width must be fixed, up to 92.</summary>
		public object? Count { get => GetValue(CountProperty); set => SetValue(CountProperty, value); }
		public static readonly DependencyProperty CountProperty = Slot(nameof(Count));

		/// <summary>The button that looks for something newer now, 24 wide.</summary>
		public object? Check { get => GetValue(CheckProperty); set => SetValue(CheckProperty, value); }
		public static readonly DependencyProperty CheckProperty = Slot(nameof(Check));

		/// <summary>The time of the loop's first frame, under the scrubber's left end.</summary>
		public string FirstTime { get => (string)GetValue(FirstTimeProperty); set => SetValue(FirstTimeProperty, value); }
		public static readonly DependencyProperty FirstTimeProperty = Words(nameof(FirstTime));

		/// <summary>The time of its last frame, under the right end.</summary>
		public string LastTime { get => (string)GetValue(LastTimeProperty); set => SetValue(LastTimeProperty, value); }
		public static readonly DependencyProperty LastTimeProperty = Words(nameof(LastTime));

		/// <summary>The tooltip over age and time. It says the facts too, for the shapes that leave them out.</summary>
		public string ClockTip { get => (string)GetValue(ClockTipProperty); set => SetValue(ClockTipProperty, value); }
		public static readonly DependencyProperty ClockTipProperty = Words(nameof(ClockTip));

		private static DependencyProperty Slot(string name) =>
			DependencyProperty.Register(name, typeof(object), typeof(RadarConsoleLayout), new PropertyMetadata(null));

		private static DependencyProperty Words(string name) =>
			DependencyProperty.Register(name, typeof(string), typeof(RadarConsoleLayout), new PropertyMetadata(""));
	}
}
