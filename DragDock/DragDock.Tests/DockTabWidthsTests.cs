using System.Linq;

namespace DragDock.Tests
{
	/// <summary>How a section's tabs share its width. Each tab: 100 whole, 60 without its group, 40 at least; the menu's button takes 28.</summary>
	public class DockTabWidthsTests
	{
		private static DockTabNeed[] Tabs(int count) => Enumerable.Repeat(new DockTabNeed(100, 60, 40), count).ToArray();

		private static void Same(double[] want, double[] got)
		{
			Assert.Equal(want.Length, got.Length);
			for (int i = 0; i < want.Length; i++) Assert.Equal(want[i], got[i], 2);
		}

		[Fact]
		public void Tabs_are_as_wide_as_their_names_when_they_fit() => Same([100, 100], DockTabWidths.Fit(Tabs(2), 0, 370, 28));

		[Fact]
		public void Exactly_enough_room_is_enough() => Same([100, 100], DockTabWidths.Fit(Tabs(2), 0, 200, 28));

		[Fact]
		public void Every_tab_drops_its_group_before_any_title_is_cut() => Same([60, 60, 60], DockTabWidths.Fit(Tabs(3), 0, 299, 28));

		[Fact]
		public void The_longest_titles_are_cut_first()
		{
			DockTabNeed[] tabs = [new(150, 120, 40), new(80, 50, 40), new(130, 100, 40)];
			Same([80, 50, 80], DockTabWidths.Fit(tabs, 0, 210, 28));
		}

		[Fact]
		public void Tabs_that_do_not_fit_lose_their_place_from_the_end()
		{
			// 199 cannot hold five at 40; with the button gone, 171 holds four.
			var widths = DockTabWidths.Fit(Tabs(5), 0, 199, 28);
			Same([42.75, 42.75, 42.75, 42.75, 0], widths);
		}

		[Fact]
		public void The_tab_in_front_always_has_a_place()
		{
			var widths = DockTabWidths.Fit(Tabs(6), 5, 170, 28);
			Same([47.33, 47.33, 0, 0, 0, 47.33], widths);
		}

		[Fact]
		public void One_tab_in_almost_no_room_gets_what_there_is() => Same([22, 0], DockTabWidths.Fit(Tabs(2), 0, 50, 28));

		[Fact]
		public void A_tab_that_must_keep_its_group_is_cut_like_a_long_title()
		{
			DockTabNeed[] tabs = [new(100, 100, 90), new(100, 60, 40)];
			Same([95, 60], DockTabWidths.Fit(tabs, 0, 155, 28));
		}
	}
}
