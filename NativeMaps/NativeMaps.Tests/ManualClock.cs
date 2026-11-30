namespace NativeMaps.Tests
{
	/// <summary>
	/// A clock that only moves when a test calls <see cref="Advance"/>, so code that waits (Task.Delay with this clock)
	/// can be tested without really waiting. Timers fire once; repeating periods are not needed yet.
	/// </summary>
	internal sealed class ManualClock : TimeProvider
	{
		private readonly Lock _gate = new();
		private readonly List<ManualTimer> _timers = new();
		private DateTimeOffset _now = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

		public override DateTimeOffset GetUtcNow()
		{
			lock (_gate)
				return _now;
		}

		public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
		{
			var timer = new ManualTimer(this, callback, state);
			timer.Change(dueTime, period);
			return timer;
		}

		/// <summary>Moves the clock forward and fires every timer that has come due.</summary>
		public void Advance(TimeSpan by)
		{
			List<ManualTimer> due;
			lock (_gate)
			{
				_now += by;
				due = _timers.Where(t => t.DueAt <= _now).ToList();
				foreach (var timer in due)
					_timers.Remove(timer);
			}
			foreach (var timer in due)
				timer.Fire();
		}

		private sealed class ManualTimer(ManualClock clock, TimerCallback callback, object? state) : ITimer
		{
			public DateTimeOffset DueAt { get; private set; }

			public bool Change(TimeSpan dueTime, TimeSpan period)
			{
				lock (clock._gate)
				{
					clock._timers.Remove(this);
					if (dueTime == Timeout.InfiniteTimeSpan)
						return true;
					DueAt = clock._now + dueTime;
					clock._timers.Add(this);
				}
				return true;
			}

			public void Fire() => callback(state);

			public void Dispose()
			{
				lock (clock._gate)
					clock._timers.Remove(this);
			}

			public ValueTask DisposeAsync()
			{
				Dispose();
				return ValueTask.CompletedTask;
			}
		}
	}
}
