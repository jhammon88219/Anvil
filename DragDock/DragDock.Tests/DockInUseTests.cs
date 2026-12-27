namespace DragDock.Tests
{
	/// <summary>Which item the user is working in (<see cref="DockLayout.InUse"/>).</summary>
	public class DockInUseTests
	{
		private readonly DockLayout _layout = new();
		private readonly DockItem _a;
		private readonly DockItem _b;
		private int _changes;

		public DockInUseTests()
		{
			_a = _layout.Add("a", "a", null);
			_b = _layout.Add("b", "b", null);
			_layout.InUseChanged += (_, _) => _changes++;
		}

		[Fact]
		public void Nothing_is_in_use_at_first() => Assert.Null(_layout.InUse);

		[Fact]
		public void Only_one_is_in_use_and_only_a_change_is_told()
		{
			_layout.Use(_a);
			_layout.Use(_a);
			_layout.Use(_b);
			Assert.Same(_b, _layout.InUse);
			Assert.Equal(2, _changes);
		}

		[Fact]
		public void Floating_and_docking_it_keep_it_in_use()
		{
			_layout.Use(_a);
			_a.Float();
			_a.Dock();
			Assert.Same(_a, _layout.InUse);
			Assert.Equal(1, _changes);
		}

		[Fact]
		public void Hiding_it_leaves_none_in_use()
		{
			_layout.Use(_a);
			_a.Hide();
			Assert.Null(_layout.InUse);
			Assert.Equal(2, _changes);
		}

		[Fact]
		public void Hiding_another_changes_nothing()
		{
			_layout.Use(_a);
			_b.Hide();
			Assert.Same(_a, _layout.InUse);
		}

		[Fact]
		public void Switching_its_feature_off_leaves_none_in_use()
		{
			_layout.Use(_a);
			_a.IsAvailable = false;
			Assert.Null(_layout.InUse);
		}

		[Fact]
		public void A_hidden_or_unavailable_one_cannot_be_in_use()
		{
			_layout.Use(_b);
			_a.Hide();
			_layout.Use(_a);
			Assert.Same(_b, _layout.InUse);
		}

		[Fact]
		public void It_is_not_something_to_save()
		{
			var saves = 0;
			_layout.Changed += (_, _) => saves++;
			_layout.Use(_a);
			_layout.Use(null);
			Assert.Equal(0, saves);
		}
	}
}
