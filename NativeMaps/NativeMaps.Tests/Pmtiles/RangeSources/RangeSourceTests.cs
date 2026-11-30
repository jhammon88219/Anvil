using NativeMaps.Core.Pmtiles.RangeSources;

namespace NativeMaps.Tests.Pmtiles.RangeSources
{
	public class RangeSourceTests
	{
		private static readonly byte[] Data = Enumerable.Range(0, 1000).Select(i => (byte)i).ToArray();

		public static TheoryData<string> Kinds => new() { "memory", "stream", "file" };

		[Theory]
		[MemberData(nameof(Kinds))]
		public async Task ReadsFromAnyOffset_AndShortOnlyAtTheEnd(string kind)
		{
			using var scope = Create(kind);
			var source = scope.Source;

			var middle = new byte[100];
			Assert.Equal(100, await source.ReadAsync(450, middle));
			Assert.Equal(Data[450..550], middle);

			var end = new byte[100];
			Assert.Equal(40, await source.ReadAsync(960, end));
			Assert.Equal(Data[960..], end[..40]);

			Assert.Equal(0, await source.ReadAsync(5000, new byte[10]));
		}

		[Theory]
		[MemberData(nameof(Kinds))]
		public async Task HandlesManyReadsAtOnce(string kind)
		{
			using var scope = Create(kind);
			var source = scope.Source;

			var reads = Enumerable.Range(0, 200).Select(async i =>
			{
				var offset = i * 7 % 900;
				var buffer = new byte[50];
				await Task.Yield();
				var read = await source.ReadAsync(offset, buffer);
				return (offset, read, buffer);
			}).ToArray();

			foreach (var (offset, read, buffer) in await Task.WhenAll(reads))
			{
				Assert.Equal(50, read);
				Assert.Equal(Data[offset..(offset + 50)], buffer);
			}
		}

		private static SourceScope Create(string kind)
		{
			switch (kind)
			{
				case "memory":
					return new SourceScope(new MemoryRangeSource(Data), null);
				case "stream":
					return new SourceScope(new StreamRangeSource(new MemoryStream(Data)), null);
				default:
					var path = Path.Combine(Path.GetTempPath(), $"nativemaps-{Guid.NewGuid():N}.bin");
					File.WriteAllBytes(path, Data);
					return new SourceScope(new FileRangeSource(path), path);
			}
		}

		private sealed class SourceScope(IRangeSource source, string? path) : IDisposable
		{
			public IRangeSource Source { get; } = source;

			public void Dispose()
			{
				Source.Dispose();
				if (path != null)
					File.Delete(path);
			}
		}
	}
}
