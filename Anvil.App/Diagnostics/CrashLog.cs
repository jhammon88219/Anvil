using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.ExceptionServices;
using System.Text;
using System.Threading;
using Anvil.Services;

namespace Anvil.Diagnostics
{
	/// <summary>
	/// A crash log written straight to disk, beside the normal logs (crash-YYYYMMDD.txt). The normal log writes in the
	/// background, so when WinUI ends the app on the spot (a fail-fast, Windows code 0xc000027b, seen 2026-12-08) the
	/// last lines, the exception among them, never reach the file. Every line here is on disk before the next statement
	/// runs.
	/// </summary>
	/// <remarks>
	/// Besides the three unhandled-exception hooks, it records every FIRST-CHANCE exception (each throw, before anything
	/// catches it). A fail-fast inside XAML may never reach our handlers at all, so the throw itself is the only trace.
	/// Most first-chance exceptions are caught and harmless; read the last ones before a crash's time. Cancellations are
	/// left out (they are routine), and a day's file stops growing at <see cref="MaxBytes"/>.
	/// </remarks>
	internal static class CrashLog
	{
		private const long MaxBytes = 5 * 1024 * 1024;

		private static string? _directory;

		// Set while this thread is writing, so an exception thrown by the write itself is not recorded again.
		[ThreadStatic] private static bool _writing;

		/// <summary>Starts recording first-chance exceptions. Call once, at launch.</summary>
		public static void Start()
		{
			_directory = StorageService.LogsDirectory;
			AppDomain.CurrentDomain.FirstChanceException += OnFirstChance;
			Write("Anvil started (crash log)");
		}

		/// <summary>Writes one entry now, with the exception and its stack when there is one.</summary>
		public static void Write(string message, Exception? exception = null)
		{
			if (_writing || _directory is null)
				return;
			_writing = true;
			try
			{
				var text = $"{DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss.fff zzz} [thread {Environment.CurrentManagedThreadId}] {message}{Environment.NewLine}"
					+ (exception is null ? "" : exception + Environment.NewLine);
				// No lock: first-chance exceptions are recorded on every thread, the UI thread among them, and a lock held
				// across a disk write would make the UI thread wait (see NoPumpLock for why that can end the app). Each
				// entry is instead one append to a file every writer opens shared, which Windows keeps whole.
				var path = Path.Combine(_directory, $"crash-{DateTime.Now:yyyyMMdd}.txt");
				var file = new FileInfo(path);
				if (file.Exists && file.Length > MaxBytes)
					return;
				var bytes = Encoding.UTF8.GetBytes(text);
				using var stream = new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete);
				stream.Write(bytes, 0, bytes.Length);
			}
			catch
			{
				// Nothing to do: this is the log of last resort.
			}
			finally
			{
				_writing = false;
			}
		}

		private static void OnFirstChance(object? sender, FirstChanceExceptionEventArgs e)
		{
			if (_writing || e.Exception is OperationCanceledException)
				return;
			// At first chance the exception's own stack holds only the frame that threw, so record where it came from.
			var where = new StackTrace(1, true).ToString();
			Write($"first chance: {e.Exception.GetType().FullName}: {e.Exception.Message}{Environment.NewLine}{where}");
		}
	}
}
