using System;
using System.Collections.Generic;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Anvil.Services
{
	/// <summary>
	/// NATIVE-MAP (bolt-on): what the map PAGE has been told about ForeCast's model field (model-field.js), kept in C# so
	/// the native map draws the same (MainWindow.NativeMapModelField.cs). <see cref="MapService"/> updates it in the same
	/// calls that send the page setModelField, setModelFieldOpacity, clearModelField and setModelFieldPanes.
	/// </summary>
	public sealed class MapModelFieldMirror : ObservableObject
	{
		private string? _descriptor;
		private double _opacity = 1;
		private IReadOnlyList<int>? _panes;

		/// <summary>Runs a change on the UI thread; null runs it at once (tests).</summary>
		public Action<Action>? Post { get; set; }

		/// <summary>The frame to show (ModelFieldFrames.DescriptorJson), or null for none.</summary>
		public string? Descriptor { get => _descriptor; private set => SetProperty(ref _descriptor, value); }

		public double Opacity { get => _opacity; private set => SetProperty(ref _opacity, value); }

		/// <summary>Which panes draw the field (null = every pane): Compare with radar keeps it out of pane 0.</summary>
		public IReadOnlyList<int>? Panes { get => _panes; private set => SetProperty(ref _panes, value); }

		/// <summary>Whether the primary pane, the one the native map is, draws the field.</summary>
		public bool DrawsInPrimaryPane => _panes is null || _panes.Contains(0);

		public void SetField(string descriptorJson) => Run(() => Descriptor = descriptorJson);

		public void SetOpacity(double opacity) => Run(() => Opacity = Math.Clamp(opacity, 0, 1));

		public void Clear() => Run(() => Descriptor = null);

		public void SetPanes(IReadOnlyList<int>? panes) => Run(() =>
		{
			Panes = panes?.ToList();
			OnPropertyChanged(nameof(DrawsInPrimaryPane));
		});

		private void Run(Action change)
		{
			if (Post is { } post) post(change);
			else change();
		}
	}
}
