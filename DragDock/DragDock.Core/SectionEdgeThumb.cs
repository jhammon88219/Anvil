using System;

namespace DragDock
{
	/// <summary>
	/// Where a section edge scroller's thumb is and how long, worked out from what its view shows. All in px along the edge.
	/// </summary>
	/// <param name="Start">How far the thumb begins from the track's start.</param>
	/// <param name="Length">How long the thumb is. 0 = everything fits, so there is none.</param>
	/// <param name="Travel">How far the thumb can move along the track.</param>
	/// <param name="Room">How far the view can scroll.</param>
	public readonly record struct SectionEdgeThumb(double Start, double Length, double Travel, double Room)
	{
		// Sizes come from layout rounding: content a hair longer than its view still fits.
		private const double Slack = 0.5;

		/// <summary>There is something to scroll.</summary>
		public bool Shows => Length > 0;

		/// <summary>The thumb for a view: as much of the track as the view shows of its content, and as far along it as the view is.</summary>
		/// <param name="track">The track's length.</param>
		/// <param name="view">The length of content that shows at once.</param>
		/// <param name="content">The content's whole length.</param>
		/// <param name="offset">How far the view is scrolled.</param>
		/// <param name="leastLength">The thumb gets no shorter than this, so that it can be grabbed; but never more than half the
		/// track for its sake, so that it can still move.</param>
		public static SectionEdgeThumb For(double track, double view, double content, double offset, double leastLength)
		{
			if (!(track > 0) || !(view > 0) || !(content > view + Slack)) return default;
			var length = Math.Max(track * view / content, Math.Min(leastLength, track / 2));
			var travel = track - length;
			var room = content - view;
			return new SectionEdgeThumb(travel * Math.Clamp(offset / room, 0, 1), length, travel, room);
		}

		/// <summary>Where the view should be once the thumb has been dragged this far.</summary>
		/// <param name="from">Where the view was when the drag began.</param>
		/// <param name="moved">How far the pointer has gone since, along the edge.</param>
		public double OffsetAfter(double from, double moved) =>
			Travel > 0 ? Math.Clamp(from + moved * Room / Travel, 0, Room) : from;
	}
}
