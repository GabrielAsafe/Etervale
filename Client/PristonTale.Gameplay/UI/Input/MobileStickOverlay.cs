using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace PristonTale.Gameplay.UI.Input;

// Drawing and contact routing use the same editable control geometry.
internal sealed class MobileStickOverlay : IDisposable
{
    private static readonly string[] Labels = ["1", "2", "3", "Run", "Inv", "Skills", "Stats", "Quest", "Party", "Menu", "Edit", "Gfx", "Perf"];
    private static readonly string[] EditorLabels = ["Save", "Reset", "Cancel"];
    private readonly Texture2D _disc;
    private readonly SpriteFont _font;
    private readonly Vector2[] _labelSizes = new Vector2[MobileShortcutBar.Count];
    private readonly Vector2[] _editorSizes = new Vector2[3];
    private readonly Vector2 _perfOnSize;

    public MobileStickOverlay(GraphicsDevice device, SpriteFont font)
    {
        _font = font;
        for (var i = 0; i < Labels.Length; i++)
        {
            _labelSizes[i] = font.MeasureString(Labels[i]);
        }
        for (var i = 0; i < EditorLabels.Length; i++)
        {
            _editorSizes[i] = font.MeasureString(EditorLabels[i]);
        }
        _perfOnSize = font.MeasureString("Perf on");
        const int size = 64;
        _disc = new Texture2D(device, size, size);
        var pixels = new Color[size * size];
        for (var y = 0; y < size; y++)
        {
            for (var x = 0; x < size; x++)
            {
                var dx = x + 0.5f - size * 0.5f;
                var dy = y + 0.5f - size * 0.5f;
                pixels[y * size + x] = dx * dx + dy * dy <= size * size * 0.25f ? Color.White : Color.Transparent;
            }
        }
        _disc.SetData(pixels);
    }

    public void Draw(SpriteBatch batch, Viewport viewport, MobileSticks sticks, bool telemetry)
    {
        if (!sticks.Enabled)
        {
            return;
        }

        batch.Begin();
        DrawStick(batch, sticks.Layout.StickBounds(viewport.Width, viewport.Height, false), sticks.Movement);
        DrawStick(batch, sticks.Layout.StickBounds(viewport.Width, viewport.Height, true), sticks.Orbit);
        for (var i = 0; i < MobileShortcutBar.Count; i++)
        {
            var enabled = telemetry && MobileShortcutBar.Action(i) == MobileShortcutAction.Telemetry;
            DrawButton(batch, sticks.Layout.ShortcutBounds(viewport.Width, viewport.Height, i), enabled ? "Perf on" : Labels[i], enabled ? _perfOnSize : _labelSizes[i]);
        }
        if (sticks.Editing)
        {
            for (var i = 0; i < EditorLabels.Length; i++)
            {
                DrawButton(batch, MobileControlLayout.EditorButton(viewport.Width, viewport.Height, i), EditorLabels[i], _editorSizes[i]);
            }
        }
        batch.End();
    }

    private void DrawButton(SpriteBatch batch, Rectangle bounds, string label, Vector2 size)
    {
        var scale = Math.Min(bounds.Width * 0.8f / Math.Max(1f, size.X), bounds.Height * 0.55f / Math.Max(1f, size.Y));
        batch.Draw(_disc, bounds, Color.Black * 0.55f);
        batch.DrawString(_font, label, new Vector2(bounds.Center.X, bounds.Center.Y), Color.White,
            0f, size * 0.5f, scale, SpriteEffects.None, 0f);
    }

    private void DrawStick(SpriteBatch batch, Rectangle bounds, Vector2 axis)
    {
        batch.Draw(_disc, bounds, Color.White * 0.18f);
        var size = Math.Max(1, bounds.Width / 3);
        var travel = (bounds.Width - size) * 0.5f;
        var x = bounds.Center.X + (int)(axis.X * travel) - size / 2;
        var y = bounds.Center.Y - (int)(axis.Y * travel) - size / 2;
        batch.Draw(_disc, new Rectangle(x, y, size, size), Color.White * 0.55f);
    }

    public void Dispose() => _disc.Dispose();
}
