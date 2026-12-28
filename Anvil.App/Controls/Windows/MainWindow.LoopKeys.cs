// ===== LOOP KEYS =====
//
// Space plays or stops the loop, Left / Right step one frame. The rule is Composites/LoopKeyInput's, shared with a floating Radar
// Console. Wired like the product and tilt keys (MainWindow.PaneKeys.cs): the root's BUBBLING KeyDown.
// Important: not on the open Radar menu, a separate window: there Space and the arrows belong to its own pickers.
using Anvil.Controls.Composites;

namespace Anvil.Controls.Windows
{
	public sealed partial class MainWindow
	{
		private void InitLoopKeys()
		{
			RootGrid.KeyDown += (_, e) => LoopKeyInput.Handle(e, ViewModel.LoopKeys);
		}
	}
}
