using NativeMaps.Core.Mvt;

namespace NativeMaps.Tests.Mvt
{
	public class MvtValueTests
	{
		[Fact]
		public void EqualityNeedsTheSameKindAndValue()
		{
			Assert.Equal(MvtValue.FromString("a"), MvtValue.FromString("a"));
			Assert.NotEqual(MvtValue.FromString("a"), MvtValue.FromString("b"));
			Assert.Equal(MvtValue.FromInt(5), MvtValue.FromInt(5));
			Assert.NotEqual(MvtValue.FromInt(5), MvtValue.FromUInt(5));
			Assert.NotEqual(MvtValue.FromFloat(1.5f), MvtValue.FromDouble(1.5));
			Assert.True(MvtValue.FromBool(true) == MvtValue.FromBool(true));
			Assert.True(MvtValue.FromBool(true) != MvtValue.FromBool(false));
		}

		[Fact]
		public void DefaultIsNone()
		{
			var value = default(MvtValue);

			Assert.Equal(MvtValueType.None, value.Type);
			Assert.False(value.TryGetString(out _));
			Assert.False(value.TryGetDouble(out _));
			Assert.False(value.TryGetBool(out _));
			Assert.Equal(string.Empty, value.ToString());
		}

		[Fact]
		public void PrintsInvariantly()
		{
			Assert.Equal("1.5", MvtValue.FromDouble(1.5).ToString());
			Assert.Equal("-3", MvtValue.FromInt(-3).ToString());
			Assert.Equal("true", MvtValue.FromBool(true).ToString());
			Assert.Equal("x", MvtValue.FromString("x").ToString());
		}

		[Fact]
		public void WidensEveryNumberToADouble()
		{
			Assert.True(MvtValue.FromInt(-2).TryGetDouble(out var i));
			Assert.Equal(-2.0, i);
			Assert.True(MvtValue.FromUInt(3).TryGetDouble(out var u));
			Assert.Equal(3.0, u);
			Assert.True(MvtValue.FromFloat(0.25f).TryGetDouble(out var f));
			Assert.Equal(0.25, f);
		}
	}
}
