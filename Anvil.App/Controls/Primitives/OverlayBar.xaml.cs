using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace Anvil.Controls.Primitives
{
	/// <summary>Which edge the bar attaches to (drives the tab/border geometry).</summary>
	public enum BarEdge
	{
		/// <summary>Bar pinned to the bottom; pull-tab sits ABOVE it (a tier of the bottom chrome).</summary>
		Bottom,
		/// <summary>Bar pinned to the top; pull-tab HANGS BELOW it (the per-pane notch).</summary>
		Top,
	}

	/// <summary>
	/// How the bar's outward edge meets whatever is beyond it. Important: Which value an instance wants depends
	/// on WHAT IS BEYOND THAT EDGE, which only the host knows - so this is never inferred here.
	/// </summary>
	public enum BarEdgeStyle
	{
		/// <summary>A 1px rule. The original treatment, and still the default.</summary>
		Hairline,
		/// <summary>
		/// The MAP is beyond it: throw a soft shadow outward onto the map. Takes layout space in the
		/// tab's row, so the surface never moves.
		/// </summary>
		CastShadow,
		/// <summary>
		/// ANOTHER TIER is directly beyond it: receive that tier's shadow as a band inside this one's
		/// own edge. Important: Not interchangeable with <see cref="CastShadow"/> - a cast band between two
		/// glued tiers would hold them apart and let the map show through the gap.
		/// </summary>
		InsetShadow,
		/// <summary>
		/// NOTHING drawn at the edge - another element owns it. The top bar while the MAP FRAME (Composites/MapEdgeFrame,
		/// 2026-11-20) traces the effect along its foot, so the two never stack. (ApplyChrome: no rule, no shadow.)
		/// </summary>
		None,
	}

	/// <summary>
	/// Chrome-only shell for an overlay bar: a theme-aware surface, a hairline card border
	/// (<c>CardStrokeColorDefaultSolidBrush</c>, same as the settings cards) that runs along the bar's edge
	/// and wraps around the tab, the optional <see cref="Primitives.OverlayBarTab"/> that collapses it, and
	/// the collapse behavior itself. The host fills <see cref="BarContent"/> with the actual controls, so
	/// section content is composed by the host.
	/// <para>
	/// SIX knobs shape it. The surface, the edge, the lapped tab and the collapse behave identically in
	/// every combination, which is the point of having one control rather than a second copy for the notch:
	/// </para>
	/// <list type="bullet">
	/// <item><see cref="Edge"/> - BOTTOM (tab above; the bottom chrome) or TOP (tab hanging below; the
	/// per-pane notch). The chevron inverts with it.</item>
	/// <item><see cref="IsIsland"/> - whether the bar spans its host edge to edge (false: a hairline on the
	/// facing edge only) or is a centred island that has to draw its own left/right edges and round its two
	/// inner corners (true: the pane notch).</item>
	/// <item><see cref="ShowTabLabel"/> - whether the tab carries a word beside its chevron, which also
	/// decides whether the tab is the fixed shared size or content-sized. Important: ON everywhere today, so every
	/// tab in the app is the same tab. It was off for the notches (four panes means four tabs, and four
	/// copies of "Hide" across the top of the map is noise where four chevrons are not) - but a wordless tab
	/// also came out a third the width and shorter, wearing the same corner radius at a smaller scale, so it
	/// read as a different tab rather than a quieter one.</item>
	/// <item><see cref="ShowTab"/> - whether this bar draws a tab at all. FALSE for both tiers of the bottom
	/// chrome, where MainWindow's rail owns the tabs; see the Important: in the XAML header for why the tab cannot
	/// stay here once two of these are stacked.</item>
	/// <item><see cref="IsRaised"/> - whether this bar is a tier RESTING ON another bar: it wears the raised
	/// surface and a tighter padding, both saying the same thing about its rank.</item>
	/// <item><see cref="EdgeStyle"/> - a rule, a shadow cast outward onto the map, or a shadow received
	/// from the tier above. Important: The host picks it, because which one is right depends on what is beyond
	/// the edge, and only the host knows that.</item>
	/// </list>
	/// </summary>
	public sealed partial class OverlayBar : UserControl
	{
		public OverlayBar()
		{
			InitializeComponent();
			ApplyChrome(); // idempotent; the XAML defaults already match Bottom + full-width + labelled.
			ApplySurface();
		}

		/// <summary>The content shown inside the bar (filled by the host - e.g. the section controls).</summary>
		public object? BarContent
		{
			get => GetValue(BarContentProperty);
			set => SetValue(BarContentProperty, value);
		}

		public static readonly DependencyProperty BarContentProperty =
			DependencyProperty.Register(nameof(BarContent), typeof(object), typeof(OverlayBar), new PropertyMetadata(null));

		/// <summary>
		/// Whether the bar is shown. Pure view state when this bar draws its own tab (the four pane notches,
		/// which is what gives them four INDEPENDENT toggles for free); driven from outside when it does not
		/// (<see cref="ShowTab"/> false - the bottom chrome's two tiers, whose tabs live on MainWindow's rail).
		/// </summary>
		public bool IsOverlayBarVisible
		{
			get => (bool)GetValue(IsOverlayBarVisibleProperty);
			set => SetValue(IsOverlayBarVisibleProperty, value);
		}

		// Important: The callback is load-bearing: the shadows are cast BY the surface, so a collapsed bar must
		// stop casting. Without it a hidden tier left its band hanging over the map with no plate under it.
		public static readonly DependencyProperty IsOverlayBarVisibleProperty =
			DependencyProperty.Register(nameof(IsOverlayBarVisible), typeof(bool), typeof(OverlayBar),
				new PropertyMetadata(true, OnChromeChanged));

		/// <summary>Top or bottom edge (default <see cref="BarEdge.Bottom"/>).</summary>
		public BarEdge Edge
		{
			get => (BarEdge)GetValue(EdgeProperty);
			set => SetValue(EdgeProperty, value);
		}

		public static readonly DependencyProperty EdgeProperty =
			DependencyProperty.Register(nameof(Edge), typeof(BarEdge), typeof(OverlayBar),
				new PropertyMetadata(BarEdge.Bottom, OnChromeChanged));

		/// <summary>
		/// A centred island rather than a bar spanning its host edge to edge. An island has two more edges
		/// to draw (left and right) and two corners to round; a full-width bar has neither, because both of
		/// those run off the side of the window.
		/// </summary>
		public bool IsIsland
		{
			get => (bool)GetValue(IsIslandProperty);
			set => SetValue(IsIslandProperty, value);
		}

		public static readonly DependencyProperty IsIslandProperty =
			DependencyProperty.Register(nameof(IsIsland), typeof(bool), typeof(OverlayBar),
				new PropertyMetadata(false, OnChromeChanged));

		/// <summary>Whether the pull-tab reads "Hide"/"Show" beside its chevron (see the class remarks).</summary>
		public bool ShowTabLabel
		{
			get => (bool)GetValue(ShowTabLabelProperty);
			set => SetValue(ShowTabLabelProperty, value);
		}

		public static readonly DependencyProperty ShowTabLabelProperty =
			DependencyProperty.Register(nameof(ShowTabLabel), typeof(bool), typeof(OverlayBar),
				new PropertyMetadata(true, OnChromeChanged));

		/// <summary>
		/// Whether this bar draws its own pull-tab. FALSE when the host owns the tab instead - which is what
		/// lets two of these stack into one piece of bottom chrome, with both tabs on a rail above the stack
		/// (a tab drawn here would land in the seam between the two tiers).
		/// </summary>
		public bool ShowTab
		{
			get => (bool)GetValue(ShowTabProperty);
			set => SetValue(ShowTabProperty, value);
		}

		public static readonly DependencyProperty ShowTabProperty =
			DependencyProperty.Register(nameof(ShowTab), typeof(bool), typeof(OverlayBar),
				new PropertyMetadata(true, OnChromeChanged));

		/// <summary>
		/// Whether this bar is a tier RESTING ON another bar rather than sitting on the map. It carries the
		/// raised surface and a tighter padding - both saying the same thing, that this tier is subordinate
		/// to the one below it.
		/// </summary>
		public bool IsRaised
		{
			get => (bool)GetValue(IsRaisedProperty);
			set => SetValue(IsRaisedProperty, value);
		}

		public static readonly DependencyProperty IsRaisedProperty =
			DependencyProperty.Register(nameof(IsRaised), typeof(bool), typeof(OverlayBar),
				new PropertyMetadata(false, OnSurfaceChanged));

		/// <summary>
		/// How this bar's outward edge meets what is beyond it - a rule, a shadow thrown onto the map, or
		/// a shadow received from the tier above. See <see cref="BarEdgeStyle"/>: the host picks, because
		/// only the host knows what is on the other side.
		/// </summary>
		public BarEdgeStyle EdgeStyle
		{
			get => (BarEdgeStyle)GetValue(EdgeStyleProperty);
			set => SetValue(EdgeStyleProperty, value);
		}

		public static readonly DependencyProperty EdgeStyleProperty =
			DependencyProperty.Register(nameof(EdgeStyle), typeof(BarEdgeStyle), typeof(OverlayBar),
				new PropertyMetadata(BarEdgeStyle.Hairline, OnChromeChanged));

		/// <summary>
		/// FLOATING: attached to no edge (the pane selectors, 2026-11-01) - every corner rounds and, without a
		/// shadow, the hairline closes all four sides. Implies an island's three-sided cast; <see cref="Edge"/> still
		/// picks which way the outward band falls.
		/// </summary>
		public bool IsFloating
		{
			get => (bool)GetValue(IsFloatingProperty);
			set => SetValue(IsFloatingProperty, value);
		}

		public static readonly DependencyProperty IsFloatingProperty =
			DependencyProperty.Register(nameof(IsFloating), typeof(bool), typeof(OverlayBar),
				new PropertyMetadata(false, OnChromeChanged));

		/// <summary>The noun on this bar's own tab ("Menu"); empty = the verb. See <see cref="OverlayBarTab.Target"/>.</summary>
		public string TabTarget
		{
			get => (string)GetValue(TabTargetProperty);
			set => SetValue(TabTargetProperty, value);
		}

		public static readonly DependencyProperty TabTargetProperty =
			DependencyProperty.Register(nameof(TabTarget), typeof(string), typeof(OverlayBar),
				new PropertyMetadata(string.Empty, OnChromeChanged));

		/// <summary>The surface's height without the tab - 0 while hidden. MainWindow lays the temporal panes and the
		/// caption band off the top bar's.</summary>
		public double SurfaceHeight => BarBorder.Visibility == Visibility.Visible ? BarBorder.ActualHeight : 0;

		/// <summary>This bar's own tab (MainWindow punches an input hole for it while the top bar is hidden).</summary>
		public FrameworkElement TabElement => Tab;

		// Both halves: IsFloating moves the face as well (it hands it to FloatOutline).
		private static void OnChromeChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
		{
			var bar = (OverlayBar)d;
			bar.ApplySurface();
			bar.ApplyChrome();
		}

		// Important: IsRaised drives BOTH halves - the face in ApplySurface, the tighter padding in ApplyChrome.
		private static void OnSurfaceChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
		{
			var bar = (OverlayBar)d;
			bar.ApplySurface();
			bar.ApplyChrome();
		}

		// Point the surface at the right tier. A visual state rather than an assignment because the value is
		// a theme brush and a C# lookup returns the OS theme's, not the app's (CLAUDE.md).
		// A FLOATING box's face is FloatOutline's (PlateOutline, which takes IsRaised itself), so the border goes clear.
		private void ApplySurface() =>
			VisualStateManager.GoToState(this, IsFloating ? "FloatingSurface"
				: IsRaised ? "RaisedSurface" : "GroundSurface", false);

		// Pick the chrome's states for the current edge and shape (the looks themselves are the XAML's - EdgeStates,
		// CornerStates, RuleStates, PaddingStates, ShadowStates) and hand the tab its part. For a BOTTOM full-width
		// hairline bar on the ground (the defaults) every state is the markup's own, so this is a no-op.
		//
		// WARNING: it is all ONE method on purpose. The knobs are not independent - the corner radius depends on
		// edge AND island - so picking them in separate handlers is how the states start disagreeing. Every call
		// picks a state in every group.
		private void ApplyChrome()
		{
			bool top = Edge == BarEdge.Top;
			bool floating = IsFloating;
			bool island = IsIsland || floating;
			bool shadowed = EdgeStyle != BarEdgeStyle.Hairline;
			bool lit = IsOverlayBarVisible;

			VisualStateManager.GoToState(this, top ? "TopEdge" : "BottomEdge", false);
			VisualStateManager.GoToState(this, floating ? "FloatingCorners"
				: !island ? "SquareCorners" : top ? "IslandTopCorners" : "IslandBottomCorners", false);
			// A FLOATING box keeps its rounded hairline even when shadowed: its halo is soft, and the line is what gives the
			// rounded corners a crisp edge (2026-11-03).
			VisualStateManager.GoToState(this, floating ? "RuleFloating"
				: shadowed ? "NoRule"
				: top ? (island ? "RuleTopIsland" : "RuleTopFull")
				: (island ? "RuleBottomIsland" : "RuleBottomFull"), false);
			VisualStateManager.GoToState(this, island ? "IslandPadding"
				: top ? "TopBarPadding"
				: IsRaised ? "RaisedPadding" : "GroundPadding", false);
			VisualStateManager.GoToState(this, !lit ? "NoShadow"
				: floating ? (shadowed ? "FloatShadow" : "FloatFlat") // both show FloatOutline (face + hairline)
				: EdgeStyle == BarEdgeStyle.CastShadow ? (island ? "CastShadowIsland" : "CastShadowEdge")
				: EdgeStyle == BarEdgeStyle.InsetShadow ? "InsetShadowEdge"
				: "NoShadow", false);

			// The tab: this bar's own, or none at all when the host draws it (see ShowTab).
			// Important: A tab wears the plate it STANDS ON, so a bar that draws its own hands it its own face.
			// (MainWindow's rail owns the other case - there the tabs stand on whichever tier is showing,
			// which is why their face moves at runtime and this one never does.)
			Tab.Edge = Edge;
			Tab.Raised = IsRaised;
			Tab.ShowLabel = ShowTabLabel;
			Tab.Target = TabTarget;
			Tab.Visibility = ShowTab ? Visibility.Visible : Visibility.Collapsed;
		}

		// x:Bind function mapping a bool to Visibility (no value-converter lookup needed).
		public Visibility VisibleWhen(bool value) =>
			value ? Visibility.Visible : Visibility.Collapsed;
	}
}
