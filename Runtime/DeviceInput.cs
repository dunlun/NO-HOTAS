using System.Collections.Generic;
using Rewired;
using UnityEngine;

namespace NoHotas
{
    public sealed partial class Plugin
    {
        static Controller DeviceAt(Player p, int index)
        {
            if (index == 0) return p.controllers.Keyboard;
            if (index == 1) return p.controllers.Mouse;
            return p.controllers.Joysticks[index-2];
        }

        static Controller PreferredDevice(Player player, List<Controller> choices, Controller current)
        {
            if (current != null && choices.Contains(current)) return current;
            if (player.controllers.Joysticks.Count>0) return player.controllers.Joysticks[0];
            return choices.Count == 0 ? null : choices[0];
        }

        void CaptureKey(Keyboard keyboard)
        {
            foreach (var key in keyboard.PollForAllKeysDown())
            {
                if (!key.success || key.keyboardKey == KeyCode.None) continue;
                // Allow a modifier by itself on release, or a chord with the next key.
                if (direct < 0 && Keyboard.IsModifierKey(key.keyboardKey))
                {
                    pendingModifier = key.elementIdentifierId;
                    continue;
                }
                candidate = key.elementIdentifierId;
                if (direct < 0)
                    foreach (var held in keyboard.PollForAllKeys())
                        if (Keyboard.IsModifierKey(held.keyboardKey))
                            modifiers |= Keyboard.KeyCodeToModifierKeyFlags(held.keyboardKey);
                return;
            }
            if (pendingModifier >= 0 && !keyboard.GetButtonById(pendingModifier))
                candidate = pendingModifier;
        }

        bool WriteBinding()
        {
            if (replacing != null && !map.ContainsElementMap(replacing)) return false;
            var keyboard = editing as Keyboard;
            if (keyboard != null)
            {
                var key = keyboard.GetKeyCodeById(candidate);
                if (key == KeyCode.None) return false;
                return replacing == null
                    ? map.CreateElementMap(target.id,direction,key,modifiers)
                    : map.ReplaceElementMap(replacing.id,target.id,direction,key,modifiers);
            }
            var kind = axis ? ControllerElementType.Axis : ControllerElementType.Button;
            return replacing == null
                ? map.CreateElementMap(target.id,direction,candidate,kind,AxisRange.Full,invert)
                : map.ReplaceElementMap(replacing.id,target.id,direction,candidate,kind,replacing.axisRange,invert);
        }
    }
}
