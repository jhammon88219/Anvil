using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Anvil.Controls.Composites
{
	/// <summary>
	/// Puts the parts of a console where they go for its width (see the XAML header). <see cref="RadarControls"/> and
	/// <see cref="ModelConsole"/> fill the slots.
	/// </summary>
	public sealed partial class RadarConsoleLayout : UserControl
	{
		// The narrowest each one-line shape works at, logical px. Under the last one it is stacked.
		private const double WidestFrom = 1360;
		private const double WideFrom = 1100;
		private const double MediumFrom = 800;
		private const double NarrowFrom = 640;

		public RadarConsoleLayout()
		{
			InitializeComponent();
			// In code because XAML's own width trigger looks at the whole window, and this follows its section.
			SizeChanged += (_, e) => VisualStateManager.GoToState(this, ShapeFor(e.NewSize.Width), false);
		}

		private static string ShapeFor(double width) => width switch
		{
			>= WidestFrom => "RadarConsoleLayoutWidest",
			>= WideFrom => "RadarConsoleLayoutWide",
			>= MediumFrom => "RadarConsoleLayoutMedium",
			>= NarrowFrom => "RadarConsoleLayoutNarrow",
			_ => "RadarConsoleLayoutStacked",
		};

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

		/// <summary>Previous, play and next.</summary>
		public object? Buttons { get => GetValue(ButtonsProperty); set => SetValue(ButtonsProperty, value); }
		public static readonly DependencyProperty ButtonsProperty = Slot(nameof(Buttons));

		/// <summary>Which frame of how many. Its own width must be fixed, up to 92.</summary>
		public object? Count { get => GetValue(CountProperty); set => SetValue(CountProperty, value); }
		public static readonly DependencyProperty CountProperty = Slot(nameof(Count));

		/// <summary>The button that looks for something newer now.</summary>
		public object? Check { get => GetValue(CheckProperty); set => SetValue(CheckProperty, value); }
		public static readonly DependencyProperty CheckProperty = Slot(nameof(Check));

		/// <summary>The tooltip over age and time. It says the facts too, for the shapes that leave them out.</summary>
		public string ClockTip { get => (string)GetValue(ClockTipProperty); set => SetValue(ClockTipProperty, value); }
		public static readonly DependencyProperty ClockTipProperty =
			DependencyProperty.Register(nameof(ClockTip), typeof(string), typeof(RadarConsoleLayout), new PropertyMetadata(""));

		private static DependencyProperty Slot(string name) =>
			DependencyProperty.Register(name, typeof(object), typeof(RadarConsoleLayout), new PropertyMetadata(null));
	}
}
