using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using Anvil.Diagnostics;
using Xunit;

namespace Anvil.Tests
{
	/// <summary>
	/// The Theme Tuner's list (ThemeTunerCatalogue) against the XAML it names. A key that is missing from one theme
	/// dictionary is a XAML parse failure when that theme draws, and an alias would make two parts change together, so both
	/// are caught here. Also the one-time update of the saved-edits file.
	/// </summary>
	public class ThemeTunerCatalogueTests
	{
		private static readonly XNamespace X = "http://schemas.microsoft.com/winfx/2006/xaml";
		private static readonly string[] Themes = { "Default", "Light", "HighContrast" };

		private static IEnumerable<ThemeTunerPart> Parts => ThemeTunerCatalogue.Places.SelectMany(p => p.Parts);

		[Fact]
		public void Every_themed_part_has_its_own_brush_in_every_theme()
		{
			var problems = new List<string>();
			foreach (var part in Parts.Where(p => !p.Themeless && p.Source != ThemeTunerCatalogue.WinUi))
			{
				var doc = Load(part.Source);
				foreach (var theme in Themes)
				{
					// A control's own resources may leave high contrast out (it then draws the default ones).
					if (theme == "HighContrast" && part.Source != ThemeTunerCatalogue.App) continue;
					var entry = ThemeDictionaries(doc).Where(d => KeyOf(d) == theme).SelectMany(d => d.Elements())
						.FirstOrDefault(e => KeyOf(e) == part.Key);
					if (entry is null) problems.Add($"{part.Id}: not in {theme}");
					// High contrast is never tuned, so it may point at a system colour's brush.
					else if (theme != "HighContrast" && entry.Name.LocalName != "SolidColorBrush") problems.Add($"{part.Id}: a {entry.Name.LocalName} in {theme}, not its own brush");
				}
			}
			Assert.True(problems.Count == 0, string.Join("\n", problems));
		}

		[Fact]
		public void Every_theme_less_part_is_one_brush_outside_the_theme_dictionaries()
		{
			foreach (var part in Parts.Where(p => p.Themeless))
			{
				var found = Load(part.Source).Descendants().Where(e => KeyOf(e) == part.Key).ToList();
				Assert.True(found.Count == 1, $"{part.Id}: found {found.Count} times");
				Assert.Equal("SolidColorBrush", found[0].Name.LocalName);
				Assert.DoesNotContain(found[0].Ancestors(), a => a.Name.LocalName.EndsWith(".ThemeDictionaries", StringComparison.Ordinal));
			}
		}

		[Fact]
		public void Names_are_unique_within_a_place()
		{
			foreach (var place in ThemeTunerCatalogue.Places)
			{
				Assert.Equal(place.Parts.Length, place.Parts.Select(p => p.Name).Distinct().Count());
			}
		}

		[Fact]
		public void Saved_edits_are_carried_to_each_part_once()
		{
			var saved = new Dictionary<string, Dictionary<string, string>>
			{
				["Dark"] = new()
				{
					["App|OverlayBarSurfaceBrush"] = "#FF0D0D0D",
					["App|OverlayBarSurfaceRaisedBrush"] = "#FF111111",
					["App|AtlasWindowFrameBrush"] = "#FF222222",
					["WinUI|SomeWinUiBrush"] = "#FF333333",
				},
			};

			Assert.True(ThemeTunerCatalogue.Migrate(saved, out var dropped));
			var dark = saved["Dark"];
			Assert.Equal("#FF0D0D0D", dark["App|OverlayBarSurfaceBrush"]);
			Assert.Equal("#FF0D0D0D", dark["App|SettingsWindowPageBrush"]);
			Assert.Equal("#FF0D0D0D", dark["App|AtlasWindowPageBrush"]);
			Assert.Equal("#FF111111", dark["App|SettingsWindowFrameBrush"]);
			Assert.Equal("#FF222222", dark["App|AtlasWindowFrameBrush"]); // a part's own edit wins
			Assert.Equal(new[] { "Dark WinUI|SomeWinUiBrush" }, dropped);

			// Resetting a part afterwards must stick: the second load copies nothing back.
			dark.Remove("App|SettingsWindowPageBrush");
			Assert.False(ThemeTunerCatalogue.Migrate(saved, out _));
			Assert.False(dark.ContainsKey("App|SettingsWindowPageBrush"));
		}

		[Fact]
		public void Every_part_the_old_edits_are_copied_to_is_listed()
		{
			var saved = new Dictionary<string, Dictionary<string, string>>
			{
				["Light"] = new() { ["App|OverlayBarSurfaceBrush"] = "#FF000001", ["App|OverlayBarSurfaceRaisedBrush"] = "#FF000002" },
			};
			ThemeTunerCatalogue.Migrate(saved, out var dropped);
			Assert.Empty(dropped);
		}

		private static string? KeyOf(XElement element) => (string?)element.Attribute(X + "Key");

		private static IEnumerable<XElement> ThemeDictionaries(XDocument doc) =>
			doc.Descendants().Where(e => e.Name.LocalName.EndsWith(".ThemeDictionaries", StringComparison.Ordinal)).SelectMany(e => e.Elements());

		// The file a source's brushes are declared in. OverlayBar's copies belong to MainWindow's top bar.
		private static XDocument Load(string source)
		{
			var root = Path.Combine(RepoRoot(), "Anvil.App");
			var name = source == ThemeTunerCatalogue.App ? "Styles.xaml" : source == "OverlayBar" ? "MainWindow.xaml" : source + ".xaml";
			var sep = Path.DirectorySeparatorChar;
			var path = Directory.EnumerateFiles(root, name, SearchOption.AllDirectories)
				.Single(f => !f.Contains($"{sep}bin{sep}") && !f.Contains($"{sep}obj{sep}"));
			return XDocument.Load(path);
		}

		private static string RepoRoot()
		{
			for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
			{
				if (File.Exists(Path.Combine(dir.FullName, "Anvil.slnx"))) return dir.FullName;
			}
			throw new InvalidOperationException("Anvil.slnx not found above the test output folder");
		}
	}
}
