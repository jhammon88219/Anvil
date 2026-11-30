using System.IO;
using System.IO.Compression;
using System.Linq;
using Anvil.Models;
using Anvil.Services;
using Xunit;

namespace Anvil.Tests
{
	/// <summary>
	/// What the native map draws a model field frame from (a port of model-field.js's data side): the descriptor, the
	/// 256 colours, the mesh and the frame's codes.
	/// </summary>
	public class ModelFieldMapTests
	{
		[Fact]
		public void ReflectivityUsesRadarsBands_CodeZeroIsTransparent()
		{
			// Codes are dBZ * 2 + 66 here (an encoding like the HRRR's): code 166 is 50 dBZ.
			var descriptor = new ModelFieldMap.Descriptor("u", "m", 2, 2, 2, 66, ModelRamps.Reflectivity, []);

			var palette = ModelFieldMap.Palette(descriptor);

			Assert.Equal(0, palette[0].A);
			Assert.Equal(((byte)0xFD, (byte)0x00, (byte)0x00, (byte)255), palette[166]);   // 50 dBZ: radar's red
			Assert.Equal(((byte)0xFD, (byte)0x00, (byte)0x00, (byte)255), palette[175]);   // 54.5 dBZ: still the 50 band
			Assert.Equal(((byte)0x04, (byte)0xE9, (byte)0xE7, (byte)255), palette[1]);     // below 5 dBZ: the first band
		}

		[Fact]
		public void OtherFieldsUseTheStopsTheDescriptorBrings()
		{
			// The shape ModelFieldFrames.DescriptorJson writes, for updraft helicity.
			var json = """
				{"url":"https://forecast/hrrr/r/f.bin","mesh":"https://forecast/hrrr/mesh.json","nx":1799,"ny":1059,
				 "scale":0.5,"offset":1,"ramp":"uh","stops":[{"v":25,"color":[60,179,113]},{"v":75,"color":[242,138,0]}]}
				""";
			var descriptor = ModelFieldMap.ReadDescriptor(json);

			Assert.Equal(1799, descriptor.Width);
			Assert.Equal(2, descriptor.Stops.Count);
			var palette = ModelFieldMap.Palette(descriptor);
			Assert.Equal(0, palette[0].A);
			Assert.Equal(((byte)60, (byte)179, (byte)113, (byte)255), palette[20]);   // (20 - 1) / 0.5 = 38: the 25 band
			Assert.Equal(((byte)242, (byte)138, (byte)0, (byte)255), palette[40]);    // 78: the 75 band
		}

		[Fact]
		public void AFrameIsInflatedWhenGzipped_AndMustHaveOneCodePerCell()
		{
			var codes = Enumerable.Range(0, 12).Select(i => (byte)i).ToArray();
			using var packed = new MemoryStream();
			using (var gzip = new GZipStream(packed, CompressionLevel.Fastest, leaveOpen: true)) gzip.Write(codes);

			Assert.Equal(codes, ModelFieldMap.ReadCodes(packed.ToArray(), 12));
			Assert.Equal(codes, ModelFieldMap.ReadCodes(codes, 12));
			Assert.Throws<InvalidDataException>(() => ModelFieldMap.ReadCodes(codes, 13));
		}

		[Fact]
		public void TheMeshIsReadAsItsLattice()
		{
			var mesh = ModelFieldMap.ReadMesh("""{"cols":1,"rows":1,"nx":3,"ny":2,"lonlat":[-100,30,-99,30,-100,31,-99,31]}""");

			Assert.Equal((1, 1, 3, 2), (mesh.Columns, mesh.Rows, mesh.Width, mesh.Height));
			Assert.Equal((-99.0, 31.0), mesh.Points[3]);
		}
	}
}
