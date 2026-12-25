using System;
using System.Collections.Generic;
using Rewired;
using UnityEngine;

namespace NoHotas
{
    public sealed partial class Plugin
    {
        sealed class ModInput
        {
            public readonly int id;
            public readonly ModifierKeyFlags flags;
            public ModInput(int element,ModifierKeyFlags chord) { id=element; flags=chord; }
            public bool Matches(int element,ModifierKeyFlags chord) { return id==element && flags==chord; }

            static readonly KeyCode[] modifierKeys={
                KeyCode.LeftControl,KeyCode.RightControl,KeyCode.LeftShift,KeyCode.RightShift,
                KeyCode.LeftAlt,KeyCode.RightAlt,KeyCode.LeftCommand,KeyCode.RightCommand
            };

            public bool Active(Controller device,bool held)
            {
                if (device.GetButtonIndexById(id)<0 ||
                    !(held ? device.GetButtonById(id) : device.GetButtonDownById(id))) return false;
                var keyboard=device as Keyboard;
                if (keyboard==null) return flags==ModifierKeyFlags.None;
                var key=keyboard.GetKeyCodeById(id);
                var current=ModifierKeyFlags.None;
                foreach (var code in modifierKeys)
                    if (code!=key && keyboard.GetKey(code)) current|=Keyboard.KeyCodeToModifierKeyFlags(code);
                return current==flags;
            }

            public static List<ModInput> Decode(string value,int legacy)
            {
                var result=new List<ModInput>();
                if (value=="" && legacy>=0) result.Add(new ModInput(legacy,ModifierKeyFlags.None));
                foreach (var entry in value.Split(','))
                {
                    var parts=entry.Split(':');
                    int element,bits;
                    if (parts.Length==2 && int.TryParse(parts[0],out element) && element>=0 &&
                        int.TryParse(parts[1],out bits) && bits>=0 && bits<=255 &&
                        !result.Exists(b=>b.Matches(element,(ModifierKeyFlags)bits)))
                        result.Add(new ModInput(element,(ModifierKeyFlags)bits));
                }
                return result;
            }

            public static string Encode(List<ModInput> inputs)
            {
                return inputs.Count==0 ? "-" : String.Join(",",inputs.ConvertAll(b=>b.id+":"+(int)b.flags).ToArray());
            }
        }
    }
}
