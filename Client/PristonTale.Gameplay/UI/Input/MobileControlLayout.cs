using Microsoft.Xna.Framework;
using PristonTale.Engine3D.Rendering;

namespace PristonTale.Gameplay.UI.Input;

public readonly record struct MobileControlLayout(float LeftX, float LeftY, float RightX, float RightY)
{
    public static MobileControlLayout From(ClientSettings settings) => new(settings.MobileLeftX, settings.MobileLeftY,
        settings.MobileRightX, settings.MobileRightY);

    public ClientSettings Apply(ClientSettings settings) => settings with
    {
        MobileLeftX = LeftX, MobileLeftY = LeftY, MobileRightX = RightX, MobileRightY = RightY
    };

    public Rectangle StickBounds(int width, int height, bool camera) => Translate(MobileSticks.Bounds(width, height, camera),
        Offset(width, height, camera));

    public Rectangle ShortcutBounds(int width, int height, int index) => Translate(MobileShortcutBar.Bounds(width, height, index),
        Offset(width, height, !MobileShortcutBar.IsLeft(index)));

    private static Rectangle Group(int width, int height, bool right)
    {
        var result = MobileSticks.Bounds(width, height, right);
        for (var index = 0; index < MobileShortcutBar.Count; index++)
        {
            if (MobileShortcutBar.IsLeft(index) != right)
            {
                result = Rectangle.Union(result, MobileShortcutBar.Bounds(width, height, index));
            }
        }
        return result;
    }

    private Point Offset(int width, int height, bool right)
    {
        var shortSide = Math.Min(width, height);
        if (shortSide < 64 || (right ? RightX == 0f && RightY == 0f : LeftX == 0f && LeftY == 0f))
        {
            return Point.Zero;
        }
        var group = Group(width, height, right);
        // Each group stays in its own half, below the editor commands and above the original bottom bar.
        var minimumX = (right ? width / 2 : 0) - group.Left;
        var maximumX = (right ? width : width / 2) - group.Right;
        var minimumY = shortSide / 8 - group.Top;
        var maximumY = height - shortSide / 4 - group.Bottom;
        return new Point(ClampOffset(right ? RightX : LeftX, shortSide, minimumX, maximumX),
            ClampOffset(right ? RightY : LeftY, shortSide, minimumY, maximumY));
    }

    private static int ClampOffset(float value, int scale, int minimum, int maximum) => minimum <= maximum
        ? Math.Clamp((int)(ClientSettings.ValidMobileOffset(value) * scale), minimum, maximum) : 0;

    private static Rectangle Translate(Rectangle box, Point offset) => new(box.X + offset.X, box.Y + offset.Y, box.Width, box.Height);

    internal MobileControlLayout Drag(int width, int height, bool right, Vector2 delta)
    {
        var side = Math.Max(1, Math.Min(width, height));
        var start = Offset(width, height, right);
        var candidate = right ? this with { RightX = (start.X + delta.X) / side, RightY = (start.Y + delta.Y) / side }
            : this with { LeftX = (start.X + delta.X) / side, LeftY = (start.Y + delta.Y) / side };
        var clamped = candidate.Offset(width, height, right);
        return right ? this with { RightX = clamped.X / (float)side, RightY = clamped.Y / (float)side }
            : this with { LeftX = clamped.X / (float)side, LeftY = clamped.Y / (float)side };
    }

    internal static Rectangle EditorButton(int width, int height, int index)
    {
        var shortSide = Math.Min(width, height);
        var size = Math.Max(1, shortSide / 10);
        var gap = Math.Max(1, shortSide / 100);
        return new Rectangle(width / 2 - (3 * size + 2 * gap) / 2 + index * (size + gap), 0, size, size);
    }
}
