using SkiaSharp;

namespace Winotch.Engine;

/// <summary>The glass tokens: the smoked capsule and the warm-graphite cards.
/// Kept apart from <see cref="ShellTheme"/> on purpose — the theme is the app's
/// flat palette (text, accents, panel fills) resolved from Windows, while these
/// are the material colors of the glass treatment, and they are opaque here with
/// the alpha applied at draw time so one palette serves the pill and the panel
/// cards at any translucency.</summary>
public sealed record GlassPalette(
    Col CapsuleTop, Col CapsuleMid, Col CapsuleBottom, Col CapsuleGlow,
    Col CapsuleEdge, Col CapsuleRim, Col CapsuleBloom, Col Halo,
    Col CardFillTop, Col CardFillBottom, Col CardStroke, Col CardSheen)
{
    /// <summary>Smoked glass: warm graphite with a paper specular and a neutral
    /// shadow. The material is still glass — a lit rim, a reflection band, a
    /// glow that pools low — but the light is the room's, not a blue lamp inside
    /// the capsule. That was the single loudest thing in the old skin.
    ///
    /// The bloom is black rather than coloured: it is the shadow the capsule
    /// throws, which is what actually seats a floating object on a desktop.
    /// </summary>
    public static GlassPalette Dark { get; } = new(
        CapsuleTop: Col.Rgba(0x1E, 0x1A, 0x15),
        CapsuleMid: Col.Rgba(0x17, 0x13, 0x0F),
        CapsuleBottom: Col.Rgba(0x24, 0x1D, 0x16),
        CapsuleGlow: Col.Rgba(0xD8, 0xC6, 0xA8),
        CapsuleEdge: Col.White,
        CapsuleRim: Col.Rgba(0xE4, 0xD8, 0xC4),
        CapsuleBloom: Col.Black,
        Halo: Col.Rgba(0xE8, 0xDF, 0xCE),
        CardFillTop: Col.Rgba(0x26, 0x21, 0x1B),
        CardFillBottom: Col.Rgba(0x1E, 0x1A, 0x15),
        CardStroke: Col.Rgba(0xF4, 0xEF, 0xE6),
        CardSheen: Col.White);

    /// <summary>Frosted daylight glass — the same geometry and highlights, with
    /// the capsule lit rather than deep, so the light theme keeps the material
    /// instead of turning into a gray box.</summary>
    public static GlassPalette Light { get; } = new(
        CapsuleTop: Col.Rgba(0xFC, 0xF9, 0xF2),
        CapsuleMid: Col.Rgba(0xF1, 0xEA, 0xDD),
        CapsuleBottom: Col.Rgba(0xE3, 0xD9, 0xC8),
        CapsuleGlow: Col.Rgba(0xC9, 0xA8, 0x7C),
        CapsuleEdge: Col.White,
        CapsuleRim: Col.Rgba(0x9A, 0x80, 0x60),
        CapsuleBloom: Col.Black,
        Halo: Col.Rgba(0x8A, 0x7A, 0x64),
        CardFillTop: Col.Rgba(0xFF, 0xFF, 0xFF),
        CardFillBottom: Col.Rgba(0xF4, 0xEE, 0xE2),
        CardStroke: Col.White,
        CardSheen: Col.White);

    public static GlassPalette For(bool light) => light ? Light : Dark;

    /// <summary>Tint the specular, never the shadow: lerping the bloom toward a
    /// light accent would turn a contact shadow into a glow, which is exactly
    /// the effect this kit removed. Kept light so the material keeps its depth
    /// rather than following the accent into a colour theme of its own.</summary>
    public GlassPalette WithAccent(Col accent) => this with
    {
        CapsuleGlow = Col.Lerp(CapsuleGlow, accent, 0.25),
        CapsuleRim = Col.Lerp(CapsuleRim, accent, 0.35),
        Halo = Col.Lerp(Halo, accent, 0.35),
        CapsuleBottom = Col.Lerp(CapsuleBottom, accent, 0.06),
    };
}

/// <summary>Painters for the smoked-glass treatment: the milled ink capsule with
/// its soft shadow and the framed graphite cards.
///
/// Self-contained on purpose: these take a <see cref="GlassPalette"/> and plain
/// geometry rather than reaching for the app palette, so the material can be
/// rendered with nothing but a canvas.</summary>
public static class GlossyGlass
{
    /// <summary>Card corner radius from the design.</summary>
    public const float CardRadius = 16f;

    private static SKColor Sk(Col color, double alpha = 1) =>
        new(color.R, color.G, color.B,
            (byte)Math.Clamp(Math.Round(255 * alpha * (color.A / 255.0)), 0, 255));

    /// <summary>Everything the capsule throws onto the desktop: a whisper of a
    /// lit rim, and the shadow that pools below it.
    ///
    /// The glass is dark, and the only light it spills sits under its bottom
    /// edge — a soft contact shadow that peaks a little way out and dies within
    /// a fifth of the capsule's height. An even halo all the way round would
    /// read as a neon outline instead.</summary>
    public static void DrawCapsuleHalo(SKCanvas canvas, SKRect rect, float radius,
        GlassPalette palette, double strength = 1)
    {
        if (strength <= 0 || rect.Width <= 0) return;

        // Just a hint of a rim, all the way round: the wall beside and above the
        // capsule keeps its own colour, so anything stronger than a whisper
        // here reads as a neon outline.
        using (var filter = SKImageFilter.CreateBlur(6f, 6f, SKShaderTileMode.Clamp))
        using (var paint = new SKPaint
        {
            Style = SKPaintStyle.Stroke,
            StrokeWidth = 6f,
            Color = Sk(palette.Halo, 0.03 * strength),
            IsAntialias = true,
            ImageFilter = filter,
        })
        {
            canvas.DrawRoundRect(rect, radius, radius, paint);
        }

        // The contact shadow, which is where almost all of the capsule's weight
        // lands: a soft dark pool on the wall below it. It is tight and
        // flat-topped — full strength from the centre out to about a third of
        // the capsule's width, gone past half of it, and gone just as fast
        // downwards, so the whole pool fits in the eighth of a height under the
        // bottom edge. A plain radial shadow would spread too far in both
        // directions; the plateau stops carry the flat top.
        var poolX = Math.Max(1f, rect.Width * 0.50f);
        var poolY = Math.Max(1f, rect.Height * 0.10f);
        canvas.Save();
        canvas.Translate(rect.MidX, rect.Bottom + rect.Height * 0.01f);
        canvas.Scale(1f, poolY / poolX);
        using (var pool = SKShader.CreateRadialGradient(
            new SKPoint(0, 0), poolX,
            [Sk(palette.CapsuleBloom, 0.24 * strength), Sk(palette.CapsuleBloom, 0.20 * strength),
                Sk(palette.CapsuleBloom, 0)],
            [0f, 0.82f, 1f], SKShaderTileMode.Clamp))
        using (var paint = new SKPaint { Shader = pool, IsAntialias = true })
        {
            canvas.DrawCircle(0, 0, poolX, paint);
        }
        canvas.Restore();
    }

    /// <summary>The capsule body: the ink gradient, the specular pooled at the
    /// bottom, and the top reflection that sells it as glass.</summary>
    public static void DrawCapsuleBody(SKCanvas canvas, SKRect rect, float radius,
        GlassPalette palette, double alpha = 1)
    {
        if (alpha <= 0 || rect.Width <= 0 || rect.Height <= 0) return;

        using var path = new SKPath();
        path.AddRoundRect(rect, radius, radius);

        // 1. The deep body: near-black at the rim, ink through the middle, and a
        //    warm lift only in the last fifth, where the specular pools.
        using (var shader = SKShader.CreateLinearGradient(
            new SKPoint(rect.Left, rect.Top), new SKPoint(rect.Left, rect.Bottom),
            [Sk(palette.CapsuleTop, alpha), Sk(palette.CapsuleMid, alpha),
                Sk(palette.CapsuleBottom, alpha)],
            [0f, 0.55f, 1f], SKShaderTileMode.Clamp))
        using (var paint = new SKPaint { Shader = shader, IsAntialias = true })
        {
            canvas.DrawPath(path, paint);
        }

        canvas.Save();
        canvas.ClipPath(path, SKClipOperation.Intersect, antialias: true);

        // 2. The specular, pooled low — the quiet sheen the capsule is built
        //    around. It is squashed vertically so it hugs the bottom edge: a
        //    circular pool of this width would still be bright at the middle of
        //    a capsule this shallow, and the middle has to stay dark.
        var glowX = Math.Max(1f, rect.Width * 0.36f);
        var glowY = Math.Max(1f, rect.Height * 0.30f);
        canvas.Save();
        canvas.Translate(rect.MidX, rect.Bottom);
        canvas.Scale(1f, glowY / glowX);
        using (var glowShader = SKShader.CreateRadialGradient(
            new SKPoint(0, 0), glowX,
            [Sk(palette.CapsuleGlow, 0.30 * alpha), Sk(palette.CapsuleGlow, 0.12 * alpha),
                Sk(palette.CapsuleGlow, 0)],
            [0f, 0.45f, 1f], SKShaderTileMode.Clamp))
        using (var glowPaint = new SKPaint { Shader = glowShader, IsAntialias = true })
        {
            canvas.DrawPath(path, glowPaint);
        }
        canvas.Restore();

        // 3. The reflection the design leads with: a bright band just under the
        //    top rim, gone by the middle. Short and strong rather than a long
        //    gentle wash — a wash this shallow is what lets the rim itself stay
        //    the brightest thing on the glass.
        var bandTop = rect.Top + rect.Height * 0.015f;
        var bandBottom = rect.Top + rect.Height * 0.09f;
        using (var bandShader = SKShader.CreateLinearGradient(
            new SKPoint(rect.Left, bandTop), new SKPoint(rect.Left, bandBottom),
            [Sk(Col.White, 0.26 * alpha), Sk(Col.White, 0)],
            [0f, 1f], SKShaderTileMode.Clamp))
        using (var bandPaint = new SKPaint { Shader = bandShader, IsAntialias = true })
        {
            canvas.DrawPath(path, bandPaint);
        }

        // 4. The lit bottom: the capsule is brightest exactly where the specular
        //    meets its own edge, a fine warm line running the width of the shape
        //    just inside the stroke. Without it the light reads as a puddle the
        //    capsule is sitting in rather than as light inside the glass.
        var lipInset = Math.Max(1.2f, rect.Height * 0.014f);
        var lip = new SKRect(rect.Left + lipInset, rect.Top + lipInset,
            rect.Right - lipInset, rect.Bottom - lipInset);
        using (var lipFilter = SKImageFilter.CreateBlur(1.1f, 1.1f, SKShaderTileMode.Clamp))
        using (var lipShader = SKShader.CreateLinearGradient(
            new SKPoint(rect.Left, rect.Top + rect.Height * 0.60f), new SKPoint(rect.Left, rect.Bottom),
            [Sk(palette.CapsuleGlow, 0), Sk(palette.CapsuleGlow, 0.42 * alpha)],
            [0f, 1f], SKShaderTileMode.Clamp))
        using (var lipPaint = new SKPaint
        {
            Style = SKPaintStyle.Stroke,
            StrokeWidth = Math.Max(1.1f, rect.Height * 0.013f),
            Shader = lipShader,
            IsAntialias = true,
            ImageFilter = lipFilter,
        })
        {
            canvas.DrawRoundRect(lip, radius - lipInset, radius - lipInset, lipPaint);
        }

        canvas.Restore();
    }

    /// <summary>The milled edge: the crisp outer stroke, the softer inner one,
    /// and the brighter paper rim along the bottom where the specular spills
    /// over the edge.</summary>
    public static void DrawCapsuleEdge(SKCanvas canvas, SKRect rect, float radius,
        GlassPalette palette, double alpha = 1)
    {
        if (alpha <= 0 || rect.Width <= 0) return;

        // A hairline of contact shadow just outside the body, so the milled rim
        // reads as a solid edge rather than as a glow bleeding off the glass.
        using (var contact = new SKPaint
        {
            Style = SKPaintStyle.Stroke,
            StrokeWidth = Math.Clamp(rect.Height * 0.016f, 1.1f, 2f),
            Color = Sk(Col.Black, 0.24 * alpha),
            IsAntialias = true,
        })
        {
            canvas.DrawRoundRect(rect, radius, radius, contact);
        }

        // The rim is lit, not dark. The capsule catches light all round its
        // upper arc and turns warm where the specular meets the bottom edge, so
        // one gradient down the vertical axis carries both — a single flat
        // stroke cannot be bright at the top and warm at the bottom.
        // The rim is a highlight, not a frame: cap it so a tall panel does not
        // wear a thick white bumper the 44px pill never shows at its scale.
        var rimWidth = Math.Clamp(rect.Height * 0.015f, 1.2f, 2.4f);
        using (var rimShader = SKShader.CreateLinearGradient(
            new SKPoint(rect.Left, rect.Top), new SKPoint(rect.Left, rect.Bottom),
            [Sk(palette.CapsuleEdge, 0.55 * alpha), Sk(palette.CapsuleEdge, 0.16 * alpha),
                Sk(palette.CapsuleRim, 0.60 * alpha)],
            [0f, 0.60f, 1f], SKShaderTileMode.Clamp))
        using (var rim = new SKPaint
        {
            Style = SKPaintStyle.Stroke,
            StrokeWidth = rimWidth,
            Shader = rimShader,
            IsAntialias = true,
        })
        {
            canvas.DrawRoundRect(rect, radius, radius, rim);
        }

        // Milled glass catches the room at its ends as well as along the top, and
        // a vertical gradient cannot say that. A second, horizontal stroke adds
        // the bright arcs down the left and right — which is what makes the ends
        // read as polished rather than as a flat silhouette.
        using (var endShader = SKShader.CreateLinearGradient(
            new SKPoint(rect.Left, rect.Top), new SKPoint(rect.Right, rect.Top),
            [Sk(palette.CapsuleEdge, 0.34 * alpha), Sk(palette.CapsuleEdge, 0),
                Sk(palette.CapsuleEdge, 0.34 * alpha)],
            [0f, 0.5f, 1f], SKShaderTileMode.Clamp))
        using (var ends = new SKPaint
        {
            Style = SKPaintStyle.Stroke,
            StrokeWidth = rimWidth * 0.9f,
            Shader = endShader,
            IsAntialias = true,
        })
        {
            canvas.DrawRoundRect(rect, radius, radius, ends);
        }

        var inset = 2.1f;
        var inner = new SKRect(rect.Left + inset, rect.Top + inset, rect.Right - inset, rect.Bottom - inset);
        using (var innerPaint = new SKPaint
        {
            Style = SKPaintStyle.Stroke,
            StrokeWidth = 1f,
            Color = Sk(palette.CapsuleEdge, 0.10 * alpha),
            IsAntialias = true,
        })
        {
            canvas.DrawRoundRect(inner, radius - inset, radius - inset, innerPaint);
        }
    }

    /// <summary>The whole capsule in one call — halo first, so it sits under the
    /// body.</summary>
    public static void DrawCapsule(SKCanvas canvas, SKRect rect, float radius,
        GlassPalette palette, double alpha = 1)
    {
        DrawCapsuleHalo(canvas, rect, radius, palette, alpha);
        DrawCapsuleBody(canvas, rect, radius, palette, alpha);
        DrawCapsuleEdge(canvas, rect, radius, palette, alpha);
    }

    /// <summary>A framed graphite glass card: translucent body, the 1px paper
    /// stroke, and the soft sheen across the top third. <paramref name="hover"/>
    /// lifts the body and the stroke for the card under the cursor.</summary>
    public static void DrawCard(SKCanvas canvas, SKRect rect, float radius,
        GlassPalette palette, double alpha = 1, double hover = 0, float strokeWidth = 1f)
    {
        if (alpha <= 0 || rect.Width <= 0 || rect.Height <= 0) return;
        hover = Math.Clamp(hover, 0, 1);

        using var path = new SKPath();
        path.AddRoundRect(rect, radius, radius);

        var lift = 0.05 * hover;
        using (var shader = SKShader.CreateLinearGradient(
            new SKPoint(rect.Left, rect.Top), new SKPoint(rect.Left, rect.Bottom),
            [Sk(palette.CardFillTop, (0.9 + lift) * alpha), Sk(palette.CardFillBottom, (0.9 + lift) * alpha)],
            [0f, 1f], SKShaderTileMode.Clamp))
        using (var paint = new SKPaint { Shader = shader, IsAntialias = true })
        {
            canvas.DrawPath(path, paint);
        }

        canvas.Save();
        canvas.ClipPath(path, SKClipOperation.Intersect, antialias: true);
        using (var sheenShader = SKShader.CreateLinearGradient(
            new SKPoint(rect.Left, rect.Top), new SKPoint(rect.Left, rect.Top + rect.Height * 0.45f),
            [Sk(palette.CardSheen, 0.05 * alpha), Sk(palette.CardSheen, 0.0)],
            [0f, 1f], SKShaderTileMode.Clamp))
        using (var sheen = new SKPaint { Shader = sheenShader, IsAntialias = true })
        {
            canvas.DrawRect(rect, sheen);
        }
        canvas.Restore();

        // The 1px stroke is brightest along the top and fades toward the bottom,
        // the way a lit rim on a pane does; a flat stroke reads as a wire frame.
        using (var strokeShader = SKShader.CreateLinearGradient(
            new SKPoint(rect.Left, rect.Top), new SKPoint(rect.Left, rect.Bottom),
            [Sk(palette.CardStroke, (0.30 + 0.22 * hover) * alpha),
                Sk(palette.CardStroke, (0.09 + 0.14 * hover) * alpha)],
            [0f, 1f], SKShaderTileMode.Clamp))
        using (var stroke = new SKPaint
        {
            Style = SKPaintStyle.Stroke,
            StrokeWidth = strokeWidth,
            Shader = strokeShader,
            IsAntialias = true,
        })
        {
            canvas.DrawRoundRect(rect, radius, radius, stroke);
        }

        // The lit edge the design leads with sits along the top: a hairline
        // brighter than the surrounding stroke, between the corner radii.
        using var topEdge = new SKPaint
        {
            Style = SKPaintStyle.Stroke,
            StrokeWidth = 1.2f * strokeWidth,
            Color = Sk(palette.CardStroke, (0.40 + 0.24 * hover) * alpha),
            IsAntialias = true,
            StrokeCap = SKStrokeCap.Round,
        };
        canvas.DrawLine(rect.Left + radius, rect.Top + 0.6f, rect.Right - radius, rect.Top + 0.6f, topEdge);
    }
}
