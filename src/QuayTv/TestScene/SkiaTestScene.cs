using System;
using DotKtX.Compose.Tizen.Host;
using SkiaSharp;

namespace DotKtX.Compose.Tizen.TestScene;

/// <summary>
/// Stand-in for the Compose scene: draws with SkiaSharp (Skia over the host's GL context) a test
/// pattern, a grid of cards with a focus ring that the arrows move and Enter presses, the last key,
/// the frame rate, and whether libskiko.so loaded. The middle stays transparent (alpha 0) so a video
/// plane beneath shows through.
/// </summary>
public sealed class SkiaTestScene : IComposeSceneHost
{
    private const int Cols = 5, Rows = 2;
    private readonly string _skikoStatus;
    private GRContext? _context;
    private float _density = 1;
    private int _focus;
    private readonly bool[] _pressed = new bool[Cols * Rows];
    private string _lastKey = "(none)";
    private long _lastFrame;
    private double _fps;
    private readonly float[] _ringPos = new float[2];

    public SkiaTestScene(string skikoStatus) => _skikoStatus = skikoStatus;

    public void Init(int width, int height, float density)
    {
        _density = density;
    }

    public bool OnKey(in RemoteKeyEvent key)
    {
        if (key.Action != RemoteKeyAction.Down) return key.Key != RemoteKey.Back;
        _lastKey = key.ToString();
        int col = _focus % Cols, row = _focus / Cols;
        switch (key.Key)
        {
            case RemoteKey.Left: col = Math.Max(0, col - 1); break;
            case RemoteKey.Right: col = Math.Min(Cols - 1, col + 1); break;
            case RemoteKey.Up: row = Math.Max(0, row - 1); break;
            case RemoteKey.Down: row = Math.Min(Rows - 1, row + 1); break;
            case RemoteKey.Enter: _pressed[_focus] = !_pressed[_focus]; return true;
            case RemoteKey.Back: return false; // the app leaves
            default: return key.Key != RemoteKey.Unknown;
        }
        _focus = row * Cols + col;
        return true;
    }

    public bool Render(in GlContextInfo gl, long nanoTime)
    {
        if (_context == null)
        {
            var proc = gl.GetProcAddress;
            var iface = GRGlInterface.CreateGles(name => EglGetProcAddress(proc, name));
            _context = GRContext.CreateGl(iface) ?? throw new InvalidOperationException("GRContext.CreateGl failed");
        }
        _context.ResetContext(); // DALi changes GL state between our frames

        var dt = _lastFrame == 0 ? 0 : (nanoTime - _lastFrame) / 1e9;
        _lastFrame = nanoTime;
        if (dt > 0) _fps = _fps * 0.9 + (1 / dt) * 0.1;

        var fbInfo = new GRGlFramebufferInfo(gl.Framebuffer, SKColorType.Rgba8888.ToGlSizedFormat());
        using var target = new GRBackendRenderTarget(gl.Width, gl.Height, 0, 8, fbInfo);
        using var surface = SKSurface.Create(_context, target, GRSurfaceOrigin.BottomLeft, SKColorType.Rgba8888);
        if (surface == null) return false;
        Draw(surface.Canvas, gl.Width, gl.Height, nanoTime / 1e9);
        surface.Canvas.Flush();
        _context.Flush();
        return true;
    }

    private void Draw(SKCanvas c, int w, int h, double t)
    {
        var d = _density;
        c.Clear(SKColors.Transparent);

        // Colour bars along the top: proves colour order (RGBA vs BGRA) and alpha.
        SKColor[] bars = { SKColors.White, SKColors.Yellow, SKColors.Cyan, SKColors.Lime, SKColors.Magenta, SKColors.Red, SKColors.Blue, SKColors.Black };
        var bw = (float)w / bars.Length;
        using (var p = new SKPaint())
        {
            for (int i = 0; i < bars.Length; i++)
            {
                p.Color = bars[i];
                c.DrawRect(i * bw, 0, bw, 24 * d, p);
            }
            // A bar sweeping across: proves continuous rendering.
            p.Color = new SKColor(255, 255, 255, 200);
            var x = (float)((t * 0.25 % 1.0) * w);
            c.DrawRect(x, 24 * d, 6 * d, 8 * d, p);
        }

        // Cards with a focus ring that glides to the focused card.
        float margin = 48 * d, gap = 16 * d;
        float cardW = (w - 2 * margin - (Cols - 1) * gap) / Cols, cardH = cardW * 9 / 16;
        float top = h - margin - Rows * cardH - (Rows - 1) * gap;
        using var card = new SKPaint { IsAntialias = true };
        for (int i = 0; i < Cols * Rows; i++)
        {
            float cx = margin + (i % Cols) * (cardW + gap), cy = top + (i / Cols) * (cardH + gap);
            card.Color = _pressed[i] ? new SKColor(0x3d, 0x7b, 0xff, 230) : new SKColor(0x22, 0x26, 0x33, 220);
            c.DrawRoundRect(cx, cy, cardW, cardH, 10 * d, 10 * d, card);
        }
        float fx = margin + (_focus % Cols) * (cardW + gap), fy = top + (_focus / Cols) * (cardH + gap);
        _ringPos[0] += (fx - _ringPos[0]) * 0.3f;
        _ringPos[1] += (fy - _ringPos[1]) * 0.3f;
        using (var halo = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 6 * d, Color = new SKColor(0, 0, 0, 140) })
            c.DrawRoundRect(_ringPos[0] - 4 * d, _ringPos[1] - 4 * d, cardW + 8 * d, cardH + 8 * d, 14 * d, 14 * d, halo);
        using (var ring = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 3 * d, Color = SKColors.White })
            c.DrawRoundRect(_ringPos[0] - 4 * d, _ringPos[1] - 4 * d, cardW + 8 * d, cardH + 8 * d, 14 * d, 14 * d, ring);

        // Status text.
        using var text = new SKPaint { IsAntialias = true, Color = SKColors.White, TextSize = 18 * d };
        using var shade = new SKPaint { Color = new SKColor(0, 0, 0, 160) };
        c.DrawRect(margin - 8 * d, 48 * d, 640 * d, 110 * d, shade);
        c.DrawText($"DotKtX.Compose.Tizen host — {w}x{h} @ {d:0.##}x, {_fps:0} fps", margin, 74 * d, text);
        c.DrawText($"last key: {_lastKey}", margin, 100 * d, text);
        c.DrawText(_skikoStatus, margin, 126 * d, text);
        c.DrawText("arrows move, OK toggles, Back leaves", margin, 152 * d, text);
    }

    public void Dispose()
    {
        _context?.Dispose();
        _context = null;
    }

    [System.Runtime.InteropServices.UnmanagedFunctionPointer(System.Runtime.InteropServices.CallingConvention.Cdecl)]
    private delegate IntPtr GetProcAddressFn([System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.LPStr)] string name);

    private static GetProcAddressFn? _gpa;

    private static IntPtr EglGetProcAddress(IntPtr proc, string name)
    {
        if (proc == IntPtr.Zero) return Native2.eglGetProcAddress(name);
        _gpa ??= System.Runtime.InteropServices.Marshal.GetDelegateForFunctionPointer<GetProcAddressFn>(proc);
        return _gpa(name);
    }

    private static class Native2
    {
        [System.Runtime.InteropServices.DllImport("EGL")]
        public static extern IntPtr eglGetProcAddress(string name);
    }
}
