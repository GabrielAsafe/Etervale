using PristonTale.Gameplay.UI.Input;

namespace PristonTale.Gameplay.UI;

public sealed partial class GameplayHud
{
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
