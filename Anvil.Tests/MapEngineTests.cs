using Anvil.Models;
using Anvil.ViewModels;
using Xunit;

namespace Anvil.Tests
{
	// The map's status line, and the camera parser MapService still uses.
	public class MapEngineTests
	{
		[Fact]
		public void Starts_by_saying_NativeMaps_is_starting()
		{
			Assert.Equal("Starting NativeMaps...", new MapEngineViewModel().Status);
		}

		[Fact]
		public void Setting_the_status_raises_it()
		{
			var engine = new MapEngineViewModel();
			var raised = false;
			engine.PropertyChanged += (_, e) => raised |= e.PropertyName == nameof(MapEngineViewModel.Status);
			engine.Status = "NativeMaps is drawing usa_full.pmtiles.";
			Assert.True(raised);
		}

		[Fact]
		public void Parses_the_pages_camera_array()
		{
			var camera = MapCameraState.Parse("[-97.51,35.47,7.25,12.5,30]");
			Assert.Equal(new MapCameraState(-97.51, 35.47, 7.25, 12.5, 30), camera);
		}

		[Theory]
		[InlineData(null)]
		[InlineData("")]
		[InlineData("null")]
		[InlineData("[1,2,3]")]
		[InlineData("[\"a\",2,3,4,5]")]
		[InlineData("not json")]
		public void Anything_else_is_no_camera(string? json) => Assert.Null(MapCameraState.Parse(json));
	}
}
