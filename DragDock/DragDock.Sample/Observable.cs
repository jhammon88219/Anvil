using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace DragDock.Sample
{
	/// <summary>Tells the views that a property changed.</summary>
	public abstract class Observable : INotifyPropertyChanged
	{
		public event PropertyChangedEventHandler? PropertyChanged;

		protected void Set<T>(ref T field, T value, [CallerMemberName] string name = "")
		{
			if (EqualityComparer<T>.Default.Equals(field, value)) return;
			field = value;
			Tell(name);
		}

		/// <summary>An empty name means all of them.</summary>
		protected void Tell(string name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
	}
}
