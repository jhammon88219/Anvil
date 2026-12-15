using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Anvil.Services;
using NativeMaps.WinUI;

namespace Anvil.Diagnostics
{
	/// <summary>
	/// TEMPORARY (2026-12-15, docs/bugs.md U18): writes every drawn map frame and every tile cache event of this run to
	/// Logs\map-zoom-trace.txt, to find why watches glitch while zooming. Debug builds only; each run starts the file over.
	/// A line is milliseconds since the trace started, the event, then its details, separated by tabs (NativeMaps.WinUI
	/// MapTrace and MapRenderer.TraceWaiting say what they mean). To remove it: delete this file and NativeMaps'
	/// MapTrace.cs, then every line marked "zoom trace".
	/// </summary>
	internal static class MapZoomTrace
	{
		// A long session can't fill the disk: about 60 MB of frames, then it stops.
		private const int MaxLines = 400_000;

		private static readonly ConcurrentQueue<string> Pending = new();
		private static readonly Stopwatch Clock = new();
		private static int _lines;

		/// <summary>Starts tracing, once per run.</summary>
		public static void Start()
		{
			if (Clock.IsRunning) return;
			Clock.Start();
			var path = Path.Combine(StorageService.LogsDirectory, "map-zoom-trace.txt");
			// The UI thread only queues the line; the file is written on a pool thread, so tracing can't cause a hitch itself.
			MapTrace.Sink = line =>
			{
				if (Interlocked.Increment(ref _lines) <= MaxLines)
					Pending.Enqueue($"{Clock.Elapsed.TotalMilliseconds:0}\t{line}");
			};
			_ = Task.Run(() => WriteAsync(path));
		}

		private static async Task WriteAsync(string path)
		{
			try
			{
				await File.WriteAllTextAsync(path, $"# started {DateTimeOffset.Now:O}{Environment.NewLine}");
				while (true)
				{
					await Task.Delay(1000);
					var text = new StringBuilder();
					while (Pending.TryDequeue(out var line)) text.AppendLine(line);
					if (text.Length > 0) await File.AppendAllTextAsync(path, text.ToString());
				}
			}
			catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
			{
				// Tracing must never disturb the app: stop it.
				MapTrace.Sink = null;
			}
		}
	}
}
