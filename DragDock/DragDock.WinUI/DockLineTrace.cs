using System.Diagnostics;

namespace DragDock.WinUI
{
	/// <summary>
	/// LINE TRACE (bolt-on, 2026-12-25): every step of dragging a line, and whatever opens or shuts a section, written through
	/// <see cref="DockTrace"/>. WHY: PastCast's Activity, shut to its title row, was dragged open and shut again by itself almost at
	/// once. The sizing rules replayed on that same layout keep it open, so the question is what the pointer reported, or who else
	/// shut it. WHAT IT FOUND: nothing
	/// was read from it. The user then said it better: sections could not be made small, they shut far too early. That was the rule
	/// itself (never under 88 px, shut at 56). It stays hooked until they confirm that is all it was.
	/// To unhook: delete the call sites marked "line trace (temporary)". This file stays, for the history.
	/// </summary>
	internal static class DockLineTrace
	{
		private static readonly Dictionary<string, bool> s_shut = new(StringComparer.Ordinal);
		private static int s_moves;

		/// <summary>A step of a drag: what happened, how far the line has been told to go, and where the pointer says it is beside
		/// where the real cursor is. The two must move together.</summary>
		internal static void Step(string what, bool isUpright, double at, double moved)
		{
			if (DockTrace.Sink is null) return;
			s_moves = what == "move" ? s_moves + 1 : 0;
			NativeMethods.GetCursorPos(out var cursor);
			DockTrace.Write($"line {what}{(s_moves > 0 ? $" {s_moves}" : "")}: {(isUpright ? "upright" : "lying")}, pointer at {at:0.0}, moved {moved:0.0}, "
				+ $"cursor {cursor.X},{cursor.Y}, button down={NativeMethods.IsPrimaryButtonDown()}");
		}

		/// <summary>The sections as they are now arranged. Writes each one that has just opened or shut, with the calls that led here.</summary>
		internal static void Arranged(DockArrangement arrangement)
		{
			if (DockTrace.Sink is null) return;
			foreach (var cell in arrangement.Cells)
			{
				if (s_shut.TryGetValue(cell.ActiveId, out var was) && was == cell.IsShut) continue;
				var isFirst = !s_shut.ContainsKey(cell.ActiveId);
				s_shut[cell.ActiveId] = cell.IsShut;
				DockTrace.Write($"section {cell.ActiveId}: {(cell.IsShut ? "SHUT" : "open")}, height {cell.Rect.Height:0.0}"
					+ (isFirst ? "" : ", by " + Callers()));
			}
		}

		private static string Callers() => string.Join(" < ", new StackTrace(2).GetFrames()
			.Select(f => f.GetMethod()).Where(m => m?.DeclaringType is not null).Take(14).Select(m => $"{m!.DeclaringType!.Name}.{m.Name}"));
	}
}
