using DragDock;
using Xunit;

namespace DragDock.Tests
{
	/// <summary>A view's room and its whole section's size, each from the other.</summary>
	public class DockViewSizeTests
	{
		[Theory]
		[InlineData(DockShape.Section, 388, 63, 390, 96)] // the frame's line at each side and the foot, the title row on top
		[InlineData(DockShape.Strip, 615, 38, 640, 40)]   // the grip at the left end
		[InlineData(DockShape.Column, 38, 575, 40, 600)]  // the grip on top
		public void The_section_is_its_view_with_its_frame_and_its_title_row_or_grip(DockShape shape, double width, double height, double sectionWidth, double sectionHeight)
		{
			var view = new DockViewSize(shape, width, height);
			Assert.Equal((sectionWidth, sectionHeight), (view.SectionWidth, view.SectionHeight));
			Assert.Equal(view, DockViewSize.In(shape, sectionWidth, sectionHeight));
			Assert.Equal(shape == DockShape.Strip, view.IsStrip);
		}

		[Fact]
		public void A_view_of_some_height_needs_a_section_that_much_higher() =>
			Assert.Equal(63, DockViewSize.In(DockShape.Section, 390, DockViewSize.SectionHeightFor(63)).Height);
	}
}
