using System.Globalization;
using SkiaSharp;

namespace Winotch.Engine;

/// <summary>Cached typefaces and text drawing helpers. Fonts come from the OS —
/// Segoe UI Variable on Windows 11, Segoe UI on Windows 10, the Fluent / MDL2
/// icon fonts for glyphs, Segoe UI Emoji for status icons. Nothing bundled.</summary>
public static class TextKit
{
    private static SKTypeface UiRegular = null!;
    private static SKTypeface UiSemibold = null!;
    private static SKTypeface UiBold = null!;
    private static string? _uiFamily;
    private static string? _uiFontFile;
    private static readonly object FontGate = new();
    private static readonly Dictionary<string, (SKTypeface Regular, SKTypeface Semibold, SKTypeface Bold)> FaceCache =
        new(StringComparer.OrdinalIgnoreCase);
    private static readonly AsyncLocal<(SKTypeface Regular, SKTypeface Semibold, SKTypeface Bold)?> ScopedFaces = new();

    // Measuring and splitting text are pure work, and an animating panel asks
    // for the same strings every frame. Memoise both per thread and reuse one
    // measuring paint: creating a native paint per glyph was the render
    // thread's largest source of churn. The caches are bounded and cheap to
    // clear; a different face changes the key, so a font switch cannot read a
    // stale width.
    private const int MeasureCacheLimit = 4096;
    private const int ElementCacheLimit = 1024;
    private const int EllipsizeCacheLimit = 2048;
    [ThreadStatic] private static Dictionary<(string Text, float Size, SKTypeface Face), float>? _measureCache;
    [ThreadStatic] private static Dictionary<string, string[]>? _elementCache;
    [ThreadStatic] private static Dictionary<(string Text, float MaxWidth, float Size, SKTypeface Face), string>? _ellipsizeCache;
    [ThreadStatic] private static SKPaint? _measurePaint;
    [ThreadStatic] private static SKPaint? _textPaint;
    [ThreadStatic] private static string? _scopeFamily;
    [ThreadStatic] private static string? _scopeFile;
    [ThreadStatic] private static (SKTypeface Regular, SKTypeface Semibold, SKTypeface Bold)? _scopeFaces;

    static TextKit()
    {
        SetUiFamily("Segoe UI Variable Text");
    }

    // The icon face is resolved by capability rather than by name, and can be
    // loaded straight from its file — private-use glyphs are never substituted,
    // so a wrong choice here draws nothing at all (see IconFont).
    private static readonly IconFontPick IconFace = IconFont.Resolve();
    private static readonly SKTypeface Mono = Pick("Cascadia Mono", "Consolas", "Courier New");
    private static readonly SKTypeface UiEmoji = Pick("Segoe UI Emoji", "Segoe UI Symbol", "Arial");

    public static SKTypeface Regular => ScopedFaces.Value?.Regular ?? UiRegular;
    public static SKTypeface Semibold => ScopedFaces.Value?.Semibold ?? UiSemibold;
    public static SKTypeface Bold => ScopedFaces.Value?.Bold ?? UiBold;
    public static SKTypeface Icons => IconFace.Face;

    /// <summary>The icon face as installed, when that is how it was found, so the
    /// other renderer (WPF, for the settings window's own glyphs) can name it.</summary>
    public static string? IconInstalledFamily =>
        IconFace.Kind == IconFontSource.Installed ? IconFace.Source : null;

    /// <summary>The font file the icon face was loaded from, when the family
    /// could not be matched by name (hidden or unenumerated fonts).</summary>
    public static string? IconFontFile =>
        IconFace.Kind == IconFontSource.FontFile ? IconFace.FilePath : null;

    /// <summary>The family name inside the resolved face — what a file-based
    /// WPF FontFamily has to name after the '#' to get the right face.</summary>
    public static string? IconFamilyName => IconFace.Face.FamilyName;

    /// <summary>False when no face could draw the icons, so every glyph comes
    /// out blank — worth saying out loud rather than looking broken.</summary>
    public static bool IconFaceResolved => IconFace.Resolved;
    public static SKTypeface Monospace => Mono;
    public static SKTypeface Emoji => UiEmoji;

    /// <summary>Switch the UI faces — every non-mono, non-icon text draw — to
    /// an installed family (or an imported font file), falling back through
    /// the OS defaults when it is missing. Called at startup and when the
    /// Appearance font setting changes. Icons, emoji and the mono faces are
    /// intentionally fixed.</summary>
    public static void SetUiFamily(string family, string? fontFile = null)
    {
        lock (FontGate)
        {
            if (!string.Equals(_uiFamily, family, StringComparison.OrdinalIgnoreCase) ||
                !string.Equals(_uiFontFile, fontFile, StringComparison.OrdinalIgnoreCase))
            {
                var faces = ResolveFacesCached(family, fontFile);
                UiRegular = faces.Regular;
                UiSemibold = faces.Semibold;
                UiBold = faces.Bold;
                _uiFamily = family;
                _uiFontFile = fontFile;
            }
        }
    }

    /// <summary>Temporarily use a monitor's selected font while painting its
    /// widget cards. Monitor profiles can have different fonts, so a card must
    /// not depend on the application-wide face alone.</summary>
    public static IDisposable UseFontFamily(string family, string? fontFile = null)
    {
        var previous = ScopedFaces.Value;
        (SKTypeface Regular, SKTypeface Semibold, SKTypeface Bold) faces;
        // The panel opens one scope per card, all with the same family. Keep
        // the last resolution per thread so the repeated calls do not take the
        // lock or build a dictionary key string every frame.
        if (_scopeFaces is { } cached &&
            string.Equals(_scopeFamily, family, StringComparison.OrdinalIgnoreCase) &&
            string.Equals(_scopeFile, fontFile, StringComparison.OrdinalIgnoreCase))
        {
            faces = cached;
        }
        else
        {
            lock (FontGate)
            {
                faces = ResolveFacesCached(family, fontFile);
            }
            _scopeFamily = family;
            _scopeFile = fontFile;
            _scopeFaces = faces;
        }
        ScopedFaces.Value = faces;
        return new FontScope(previous);
    }

    private sealed class FontScope((SKTypeface Regular, SKTypeface Semibold, SKTypeface Bold)? previous) : IDisposable
    {
        private bool _disposed;

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            ScopedFaces.Value = previous;
        }
    }

    private static (SKTypeface Regular, SKTypeface Semibold, SKTypeface Bold) ResolveFacesCached(
        string family, string? fontFile)
    {
        var key = $"{family}\0{fontFile}";
        if (FaceCache.TryGetValue(key, out var cached)) return cached;
        var faces = ResolveFaces(family, fontFile);
        FaceCache[key] = faces;
        return faces;
    }

    private static (SKTypeface Regular, SKTypeface Semibold, SKTypeface Bold) ResolveFaces(
        string family, string? fontFile)
    {
        if (!string.IsNullOrWhiteSpace(fontFile))
        {
            var fileFace = SKTypeface.FromFile(fontFile);
            if (fileFace is not null) return (fileFace, fileFace, fileFace);
        }
        return (
            Pick(family, "Segoe UI Variable Text", "Segoe UI"),
            Pick(family, "Segoe UI Variable Text", "Segoe UI", weight: SKFontStyleWeight.SemiBold),
            Pick(family, "Segoe UI Variable Text", "Segoe UI", weight: SKFontStyleWeight.Bold));
    }

    private static SKTypeface Pick(string primary, string fallback, string last,
        SKFontStyleWeight weight = SKFontStyleWeight.Normal, int probeGlyph = 'A')
    {
        foreach (var family in new[] { primary, fallback, last })
        {
            if (TryFamily(family, weight, probeGlyph) is { } face) return face;
        }
        return TryFamily("Arial", SKFontStyleWeight.Normal, probeGlyph) ?? SKTypeface.Default;
    }

    /// <summary>Resolve one family, rejecting the face the font manager hands
    /// back for a family that is not installed (so the caller tries the next
    /// candidate) and any face that cannot draw the glyph it is about to be
    /// asked for. Both rejections matter: without them the first candidate
    /// always "wins", even when it does not exist.</summary>
    private static SKTypeface? TryFamily(string family, SKFontStyleWeight weight, int probeGlyph)
    {
        var face = SKTypeface.FromFamilyName(family, weight, SKFontStyleWidth.Normal, SKFontStyleSlant.Upright);
        if (face is null || !FontFallback.Matches(family, face.FamilyName)) return null;
        return FontFallback.CanDraw(face.GetGlyph(probeGlyph)) ? face : null;
    }

    public static float Measure(string text, float size, SKTypeface? face = null)
    {
        if (string.IsNullOrEmpty(text)) return 0;
        face ??= Regular;

        var cache = _measureCache ??= new();
        var key = (text, size, face);
        if (cache.TryGetValue(key, out var width)) return width;

        var paint = _measurePaint ??= new SKPaint { IsAntialias = true };
        paint.Typeface = face;
        paint.TextSize = size;
        paint.Color = SKColors.White;
        width = paint.MeasureText(text);

        if (cache.Count >= MeasureCacheLimit) cache.Clear();
        cache[key] = width;
        return width;
    }

    public static SKPaint NewPaint(float textSize, SKTypeface face, Col color) =>
        new()
        {
            Typeface = face,
            TextSize = textSize,
            Color = color.ToSk(),
            IsAntialias = true,
        };

    /// <summary>One paint per render thread, reused by every text draw. A
    /// SkiaSharp paint wraps a native allocation; a fresh one per glyph or line
    /// cost more than the draws themselves on the CPU surface.</summary>
    private static SKPaint PaintFor(SKTypeface face, float size, Col color)
    {
        var paint = _textPaint ??= new SKPaint { IsAntialias = true };
        paint.Typeface = face;
        paint.TextSize = size;
        paint.Color = color.ToSk();
        return paint;
    }

    /// <summary>Draw text left-aligned; (x, y) is the top-left of the text box.
    ///
    /// <paramref name="tracking"/> is letter spacing in pixels. Small caps
    /// labels set solid at 8–9px read as a smudge; half a pixel of tracking is
    /// what makes them legible without turning them into a shout. Leave it at
    /// zero for body copy — only kickers and display sizes want it.</summary>
    public static void Draw(SKCanvas canvas, string text, float x, float y,
        float size, Col color, SKTypeface? face = null, float tracking = 0)
    {
        if (string.IsNullOrEmpty(text)) return;
        var paint = PaintFor(face ?? Regular, size, color);
        var baseline = y - paint.FontMetrics.Ascent;
        if (Math.Abs(tracking) < 0.01f)
        {
            canvas.DrawText(text, x, baseline, paint);
            return;
        }
        DrawRun(canvas, paint, TextElements(text), x, baseline, tracking);
    }

    /// <summary>Width of a string drawn with <paramref name="tracking"/> — the
    /// tracking applies between glyphs but not after the last one, so a
    /// right-aligned kicker lands exactly on its margin.</summary>
    public static float MeasureTracked(string text, float size, SKTypeface face, float tracking)
    {
        if (string.IsNullOrEmpty(text)) return 0;
        if (Math.Abs(tracking) < 0.01f) return Measure(text, size, face);
        var glyphs = TextElements(text);
        var total = tracking * (glyphs.Length - 1);
        foreach (var glyph in glyphs) total += Measure(glyph, size, face);
        return total;
    }

    /// <summary>Draw a pre-split run of text elements, advancing by each
    /// element's own width plus the tracking. Text elements rather than chars:
    /// a surrogate pair or a letter with its combining mark is one glyph run,
    /// and drawing its halves separately produces two broken marks.</summary>
    private static void DrawRun(SKCanvas canvas, SKPaint paint, string[] glyphs,
        float x, float baseline, float tracking)
    {
        for (var i = 0; i < glyphs.Length; i++)
        {
            canvas.DrawText(glyphs[i], x, baseline, paint);
            x += Measure(glyphs[i], paint.TextSize, paint.Typeface) + tracking;
        }
    }

    /// <summary>Split text into its glyph runs (see <see cref="DrawRun"/>).
    /// Cached: tracked captions redraw every frame while the panel animates,
    /// and a grapheme walk plus a list of substrings per label per frame is
    /// exactly the churn that makes the overlay feel sticky.</summary>
    private static string[] TextElements(string text)
    {
        var cache = _elementCache ??= new(StringComparer.Ordinal);
        if (cache.TryGetValue(text, out var cached)) return cached;

        var glyphs = new List<string>();
        var walker = StringInfo.GetTextElementEnumerator(text);
        while (walker.MoveNext()) glyphs.Add((string)walker.Current);

        var array = glyphs.ToArray();
        if (cache.Count >= ElementCacheLimit) cache.Clear();
        cache[text] = array;
        return array;
    }

    /// <summary>Draw text left-aligned on x with its line centred on centerY —
    /// the vertical twin of DrawCentered, for stacked lines. Draw takes the
    /// line's top instead, which would need per-font guessing to line two
    /// stacked lines up.</summary>
    public static void DrawLeftCentered(SKCanvas canvas, string text, float x, float centerY,
        float size, Col color, SKTypeface? face = null)
    {
        if (string.IsNullOrEmpty(text)) return;
        var paint = PaintFor(face ?? Regular, size, color);
        var metrics = paint.FontMetrics;
        var baseline = centerY - (metrics.Ascent + metrics.Descent) / 2;
        canvas.DrawText(text, x, baseline, paint);
    }

    /// <summary>Draw text centered horizontally on centerX and vertically on
    /// centerY (cap height centered, not full line box).
    ///
    /// <paramref name="tracking"/> is letter spacing in pixels. Tracking is a
    /// size-dependent property of type — the same string drawn larger reads too
    /// loose at the font's natural advances — so it is a per-call value here
    /// rather than something baked into the face. Leave it at zero for anything
    /// small: only display sizes are worth the per-glyph placement this costs.
    /// </summary>
    public static void DrawCentered(SKCanvas canvas, string text, float centerX, float centerY,
        float size, Col color, SKTypeface? face = null, float tracking = 0)
    {
        if (string.IsNullOrEmpty(text)) return;
        var typeface = face ?? Regular;
        var paint = PaintFor(typeface, size, color);
        var metrics = paint.FontMetrics;
        var baseline = centerY - (metrics.Ascent + metrics.Descent) / 2;

        if (Math.Abs(tracking) < 0.01f)
        {
            var width = Measure(text, size, typeface);
            canvas.DrawText(text, centerX - width / 2, baseline, paint);
            return;
        }

        // Place each glyph by hand so the tracking applies between letters but
        // not after the last one, and centre the spaced string rather than the
        // natural one. Measure each element once and centre on their sum: the
        // whole string's measure includes kerning that per-glyph placement does
        // not, so using it here would bias the block a pixel or two off centre.
        var glyphs = TextElements(text);
        var total = tracking * (glyphs.Length - 1);
        foreach (var glyph in glyphs) total += Measure(glyph, size, typeface);
        DrawRun(canvas, paint, glyphs, centerX - total / 2, baseline, tracking);
    }

    /// <summary>Draw text word-wrapped to maxWidth, starting at the top-left
    /// (x, y) with the given spacing between lines; returns the number of
    /// lines drawn. Wrapping is greedy word-wrap (see TextLayout.Wrap).</summary>
    public static int DrawWrapped(SKCanvas canvas, string text, float x, float y,
        float maxWidth, float size, Col color, SKTypeface? face = null, float lineHeight = 15f)
    {
        if (string.IsNullOrEmpty(text)) return 0;
        var lines = TextLayout.Wrap(text, maxWidth, s => Measure(s, size, face));
        var cursor = y;
        foreach (var line in lines)
        {
            Draw(canvas, line, x, cursor, size, color, face);
            cursor += lineHeight;
        }
        return lines.Count;
    }

    public static float LineHeight(float size, SKTypeface? face = null)
    {
        var paint = PaintFor(face ?? Regular, size, Col.White);
        var metrics = paint.FontMetrics;
        return metrics.Descent - metrics.Ascent;
    }

    /// <summary>Shorten text to fit maxWidth, appending an ellipsis. Lives here
    /// rather than in the shell's UI helpers so a composition can fit its own
    /// strings without dragging in the app palette.</summary>
    public static string Ellipsize(string text, float maxWidth, float size, SKTypeface? face = null)
    {
        face ??= Regular;
        var cache = _ellipsizeCache ??= new();
        var key = (text, maxWidth, size, face);
        // The fitted result is what every repaint needs. Without this memo the
        // loop below re-creates and re-hashes every prefix on each frame for a
        // long track title or calendar line, even though the measure cache
        // makes the measurements themselves cheap.
        if (cache.TryGetValue(key, out var fitted)) return fitted;

        var result = text;
        if (Measure(text, size, face) > maxWidth)
        {
            const string ellipsis = "\u2026";
            var ellipsisWidth = Measure(ellipsis, size, face);
            var budget = Math.Max(1, maxWidth - ellipsisWidth);
            result = ellipsis;
            for (var len = text.Length - 1; len > 0; len--)
            {
                var candidate = text[..len];
                if (Measure(candidate, size, face) <= budget)
                {
                    result = candidate.TrimEnd() + ellipsis;
                    break;
                }
            }
        }

        if (cache.Count >= EllipsizeCacheLimit) cache.Clear();
        cache[key] = result;
        return result;
    }
}
