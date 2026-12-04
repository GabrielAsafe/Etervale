using PristonTale.Gameplay.UI.Input;

namespace PristonTale.Gameplay.UI;

public sealed partial class GameplayHud
{
    internal MobileShortcutAction MobileCombatActions { get; private set; }

    internal bool MobileWorldTouchAllowed(Microsoft.Xna.Framework.Point point)
    {
        if (!_context.IsWindowActive || !MobileSticksAllowed || _context.Presentation.AwaitingConfirmation)
        {
            return false;
        }
        var layout = Layout();
        var pointer = layout.ToLogical(point);
        var design = new Microsoft.Xna.Framework.Point(pointer.X, pointer.Y - layout.BottomOffset);
        return !Captures(layout, pointer, design) && !_chat.Window.Contains(layout, pointer, SideWindowOpen);
    }
    private int _mobileTextBox;

    private void SyncMobileTextInput(bool clicked, Microsoft.Xna.Framework.Point pointer = default, HudLayout layout = default)
    {
        if (_context.PlatformInput is not { } input)
        {
            return;
        }
        var box = !_context.IsWindowActive || _context.Presentation.AwaitingConfirmation ? 0
            : _countBox.IsOpen ? 1 : _personalShop.SignOpen ? 2 : _clanWindow.Typing ? 3 : _chat.KeyboardCaptured ? 4 : 0;
        if (box == 0)
        {
            if (_mobileTextBox != 0)
            {
                input.HideTextInput();
            }
        }
        else if (box != _mobileTextBox || clicked && box == 4 && _chat.Window.Contains(layout, pointer, SideWindowOpen))
        {
            input.ShowTextInput();
        }
        _mobileTextBox = box;
    }

    private void ApplyMobileShortcuts(MobileShortcutAction actions)
    {
        if ((actions & MobileShortcutAction.Edit) != 0)
        {
            _context.PlatformInput.Sticks.BeginEditing();
            return;
        }
        if ((actions & MobileShortcutAction.Telemetry) != 0)
        {
            var settings = _context.Presentation.Requested;
            _context.Presentation.Requested = settings with { PerformanceTelemetry = !settings.PerformanceTelemetry };
        }
        if ((actions & MobileShortcutAction.Graphics) != 0)
        {
            _systemMenu = false;
            _settingsOpen = true;
            return;
        }
        if ((actions & MobileShortcutAction.Chat) != 0)
        {
            _chat.Window.OpenInput();
            return;
        }
        if ((actions & MobileShortcutAction.Map) != 0)
        {
            _mapVisible = !_mapVisible;
        }
        MobileCombatActions = actions & (MobileShortcutAction.Target | MobileShortcutAction.Attack | MobileShortcutAction.Skill
            | MobileShortcutAction.Talk | MobileShortcutAction.Item | MobileShortcutAction.Loot);
        // Keep one window transition per frame. A window opening also stops the sticks at the gameplay boundary.
        if ((actions & MobileShortcutAction.Inventory) != 0)
        {
            TogglePanel(_inventorySlide);
            HelpPetKey("InvenTory");
        }
        else if ((actions & MobileShortcutAction.Skills) != 0)
        {
            TogglePanel(_skillSlide);
            HelpPetKey("Skill");
        }
        else if ((actions & MobileShortcutAction.Status) != 0)
        {
            TogglePanel(_statusSlide);
            HelpPetKey("CarStatus");
        }
        else if ((actions & MobileShortcutAction.Quest) != 0)
        {
            ToggleQuestWindow();
            HelpPetKey("Quest");
        }
        else if ((actions & MobileShortcutAction.Party) != 0)
        {
            TogglePartyWindow();
            HelpPetKey("Party");
        }
        else if ((actions & MobileShortcutAction.System) != 0)
        {
            _systemMenu = !_systemMenu;
            HelpPetKey("System");
        }

        if ((actions & MobileShortcutAction.Run) != 0)
        {
            RunToggleRequested?.Invoke();
            HelpPetKey("RunAndWalk");
        }

        // The belt controller retains the same inventory checks, pending requests and server authority as D1-D3.
        for (var box = 0; box < BeltKeys.Length; box++)
        {
            if ((actions & MobileShortcutBar.Action(box)) != 0)
            {
                _inventory.BeltKey(box, false);
                HelpPetKey("Potion_ShortKey", KeyIndex + box);
            }
        }
    }
}
