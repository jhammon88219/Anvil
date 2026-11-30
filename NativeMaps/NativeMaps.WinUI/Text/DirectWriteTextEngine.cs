using System.Reflection;
using System.Text;
using NativeMaps.Core.Styles;
using NativeMaps.Core.Text;
using Vortice.DCommon;
using Vortice.DirectWrite;

namespace NativeMaps.WinUI.Text
{
	/// <summary>
	/// The label text engine on Windows: DirectWrite, with the Noto Sans faces that ship inside this assembly.
	/// </summary>
	/// <remarks>
	/// <para>
	/// Shaping here is the simple kind: each character maps to the font's glyph for it, and glyphs advance by their
	/// widths. That gives the right letters for Latin, Greek and Cyrillic, the scripts Noto Sans covers, but not kerning:
	/// Noto keeps its kerning (the tightening of pairs such as "AV") in the OpenType GPOS table, which only DirectWrite's
	/// text analyzer applies; the legacy kerning call below finds nothing in Noto and is kept for fonts that have one.
	/// The text analyzer would also bring scripts that need full shaping (Arabic joining, Devanagari reordering). It can
	/// replace <see cref="Shape"/> later without changing anything else.
	/// </para>
	/// <para>
	/// Fonts are looked up by name. The built-in Noto Sans faces are embedded resources; DirectWrite reads fonts from
	/// files, so the first engine in a process writes them to a NativeMaps folder under the user's temporary files (once;
	/// later runs reuse them). Apps add their own with <see cref="RegisterFont"/>.
	/// </para>
	/// </remarks>
	internal sealed class DirectWriteTextEngine : ITextEngine, IDisposable
	{
		private readonly IDWriteFactory _factory;
		private readonly Dictionary<string, Face> _faces = new(StringComparer.OrdinalIgnoreCase);

		public DirectWriteTextEngine()
		{
			_factory = DWrite.DWriteCreateFactory<IDWriteFactory>(FactoryType.Isolated);
			var folder = ExtractFonts();
			RegisterFont(LabelFonts.NotoSansRegular, Path.Combine(folder, "NotoSans-Regular.ttf"));
			RegisterFont(LabelFonts.NotoSansMedium, Path.Combine(folder, "NotoSans-Medium.ttf"));
			RegisterFont(LabelFonts.NotoSansItalic, Path.Combine(folder, "NotoSans-Italic.ttf"));
		}

		/// <summary>
		/// Makes the font in <paramref name="path"/> (TrueType or OpenType; <paramref name="faceIndex"/> picks one face
		/// from a .ttc collection) available to styles as <paramref name="name"/>. Registering a name again replaces it.
		/// </summary>
		/// <exception cref="ArgumentException">DirectWrite cannot read the file as a font.</exception>
		public void RegisterFont(string name, string path, int faceIndex = 0)
		{
			ArgumentException.ThrowIfNullOrWhiteSpace(name);
			ArgumentException.ThrowIfNullOrWhiteSpace(path);
			if (!File.Exists(path))
				throw new FileNotFoundException("The font file does not exist.", path);

			using var fontFile = _factory.CreateFontFileReference(Path.GetFullPath(path), null);
			IDWriteFontFace? face = null;
			// The file's own outline format decides the face type; trying each in turn avoids parsing the font here.
			foreach (var type in new[] { FontFaceType.Truetype, FontFaceType.Cff, FontFaceType.TruetypeCollection, FontFaceType.OpentypeCollection })
			{
				try
				{
					face = _factory.CreateFontFace(type, [fontFile], (uint)faceIndex, FontSimulations.None);
					if (face != null)
						break;
				}
				catch (SharpGen.Runtime.SharpGenException)
				{
				}
			}
			if (face == null)
				throw new ArgumentException($"DirectWrite cannot read {path} as a font.", nameof(path));

			if (_faces.Remove(name, out var previous))
				previous.Dispose();
			_faces[name] = new Face(face, face.QueryInterface<IDWriteFontFace1>(), face.Metrics, name);
		}

		public ShapedText Shape(string text, string font)
		{
			ArgumentNullException.ThrowIfNull(text);
			var face = FaceFor(font);
			font = face.Name;
			var unitsPerEm = (float)face.Metrics.DesignUnitsPerEm;

			var codePoints = new List<uint>(text.Length);
			foreach (var rune in text.EnumerateRunes())
				codePoints.Add((uint)rune.Value);
			var indices = face.FontFace.GetGlyphIndices(codePoints.ToArray());

			var metrics = new GlyphMetrics[indices.Length];
			face.FontFace.GetDesignGlyphMetrics(indices, metrics, false);

			// Kerning adjusts each glyph's advance by a little, for pairs that look too far apart (such as "AV").
			var kerning = new int[indices.Length];
			if (indices.Length > 1 && face.FontFace1.HasKerningPairs())
				face.FontFace1.GetKerningPairAdjustments((uint)indices.Length, indices, kerning);

			var glyphs = new ShapedGlyph[indices.Length];
			var x = 0f;
			for (var i = 0; i < indices.Length; i++)
			{
				glyphs[i] = new ShapedGlyph(new GlyphKey(font, indices[i]), x);
				x += (metrics[i].AdvanceWidth + kerning[i]) / unitsPerEm;
			}
			return new ShapedText(glyphs, x, face.Metrics.Ascent / unitsPerEm, face.Metrics.Descent / unitsPerEm);
		}

		public GlyphBitmap? Rasterize(GlyphKey glyph, float pixelSize)
		{
			var face = FaceFor(glyph.Font);
			var run = new GlyphRun
			{
				FontFace = face.FontFace,
				FontEmSize = pixelSize,
				Indices = [glyph.GlyphIndex],
				Advances = [0f],
				Offsets = [default],
			};

			// Natural rendering gives smooth, anti-aliased edges; DirectWrite then hands them out as ClearType's three
			// samples per pixel, which are averaged back to one coverage value.
			using var analysis = _factory.CreateGlyphRunAnalysis(run, 1f, null, RenderingMode.Natural, MeasuringMode.Natural, 0, 0);
			var bounds = analysis.GetAlphaTextureBounds(TextureType.Cleartype3x1);
			var width = bounds.Right - bounds.Left;
			var height = bounds.Bottom - bounds.Top;
			if (width <= 0 || height <= 0)
				return null;

			var samples = new byte[width * height * 3];
			analysis.CreateAlphaTexture(TextureType.Cleartype3x1, bounds, samples, (uint)samples.Length);
			var coverage = new byte[width * height];
			for (var i = 0; i < coverage.Length; i++)
				coverage[i] = (byte)((samples[i * 3] + samples[i * 3 + 1] + samples[i * 3 + 2]) / 3);
			return new GlyphBitmap(width, height, bounds.Left, bounds.Top, coverage);
		}

		public void Dispose()
		{
			foreach (var face in _faces.Values)
				face.Dispose();
			_faces.Clear();
			_factory.Dispose();
		}

		// The registered font of that name, or the default font when there is none.
		private Face FaceFor(string font) =>
			font != null && _faces.TryGetValue(font, out var face) ? face : _faces[LabelFonts.Default];

		// Writes the embedded fonts to disk once, keyed by assembly version so an update brings new files.
		private static string ExtractFonts()
		{
			var assembly = Assembly.GetExecutingAssembly();
			var version = assembly.GetName().Version?.ToString() ?? "0";
			var folder = Path.Combine(Path.GetTempPath(), "NativeMaps", "Fonts", version);
			Directory.CreateDirectory(folder);
			foreach (var file in new[] { "NotoSans-Regular.ttf", "NotoSans-Medium.ttf", "NotoSans-Italic.ttf" })
			{
				var path = Path.Combine(folder, file);
				if (File.Exists(path))
					continue;
				var resource = "NativeMaps.WinUI.Fonts." + file;
				using var stream = assembly.GetManifestResourceStream(resource)
					?? throw new InvalidOperationException($"The font resource {resource} is missing from the assembly.");
				// Written under a temporary name and then renamed, so a half-written file is never picked up.
				var partial = path + "." + Guid.NewGuid().ToString("N") + ".partial";
				using (var output = File.Create(partial))
					stream.CopyTo(output);
				try
				{
					File.Move(partial, path);
				}
				catch (IOException) when (File.Exists(path))
				{
					File.Delete(partial); // another map view got there first
				}
			}
			return folder;
		}

		private sealed record Face(IDWriteFontFace FontFace, IDWriteFontFace1 FontFace1, FontMetrics Metrics, string Name) : IDisposable
		{
			public void Dispose()
			{
				FontFace1.Dispose();
				FontFace.Dispose();
			}
		}
	}
}
