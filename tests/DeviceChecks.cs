// Exercise the real device selection, key capture and map writer without Unity.
using System;
using System.Collections.Generic;
using Rewired;
using UnityEngine;

namespace UnityEngine
{
    enum KeyCode { None, LeftControl, K, RightControl, LeftShift, RightShift, LeftAlt, RightAlt, LeftCommand, RightCommand }
}
namespace Rewired
{
    enum Pole { Positive, Negative }
    enum ModifierKeyFlags { None, Control }
    enum ControllerElementType { Button, Axis }
    enum AxisRange { Full, Negative }
    class Controller
    {
        public int GetButtonIndexById(int id) { return id; }
        public virtual bool GetButtonById(int id) { return id==3; }
        public virtual bool GetButtonDownById(int id) { return false; }
    }
    class Mouse : Controller {}
    class Joystick : Controller {}
    class Player
    {
        public readonly Devices controllers = new Devices();
    }
    class Devices
    {
        public Keyboard Keyboard = new Keyboard();
        public Mouse Mouse = new Mouse();
        public readonly List<Joystick> Joysticks = new List<Joystick>();
    }
    class Key
    {
        public bool success = true;
        public KeyCode keyboardKey;
        public int elementIdentifierId;
        public Key(KeyCode code) { keyboardKey=code; elementIdentifierId=(int)code+50; }
    }
    class Keyboard : Controller
    {
        public Key[] down = new Key[0], held = new Key[0];
        public Key[] PollForAllKeysDown() { return down; }
        public Key[] PollForAllKeys() { return held; }
        public override bool GetButtonById(int id) { return Array.Exists(held,k=>k.elementIdentifierId==id); }
        public override bool GetButtonDownById(int id) { return Array.Exists(down,k=>k.elementIdentifierId==id); }
        public bool GetKey(KeyCode key) { return Array.Exists(held,k=>k.keyboardKey==key); }
        public static bool IsModifierKey(KeyCode code) { return code==KeyCode.LeftControl; }
        public static ModifierKeyFlags KeyCodeToModifierKeyFlags(KeyCode code) { return ModifierKeyFlags.Control; }
        public KeyCode GetKeyCodeById(int id) { return (KeyCode)(id-50); }
    }
    class ActionElementMap { public int id=27; public AxisRange axisRange=AxisRange.Negative; }
    class ControllerMap
    {
        public bool current=true;
        public bool ContainsElementMap(ActionElementMap e) { return current; }
        public bool CreateElementMap(int action,Pole pole,KeyCode code,ModifierKeyFlags mods)
        { return action==27 && pole==Pole.Negative && code==KeyCode.K && mods==ModifierKeyFlags.Control; }
        public bool ReplaceElementMap(int old,int action,Pole pole,KeyCode code,ModifierKeyFlags mods)
        { return old==27 && CreateElementMap(action,pole,code,mods); }
        public bool CreateElementMap(int action,Pole pole,int id,ControllerElementType kind,AxisRange range,bool invert)
        { return action==27 && id==3 && kind==ControllerElementType.Button && range==AxisRange.Full && !invert; }
        public bool ReplaceElementMap(int old,int action,Pole pole,int id,ControllerElementType kind,AxisRange range,bool invert)
        { return old==27 && action==27 && id==5 && kind==ControllerElementType.Axis && range==AxisRange.Negative && invert; }
    }
}
namespace NoHotas
{
    public sealed partial class Plugin
    {
        Controller editing;
        const int AirbrakeSlot=4;
        ControllerMap map=new ControllerMap();
        ActionElementMap target=new ActionElementMap(), replacing;
        Pole direction=Pole.Negative;
        ModifierKeyFlags modifiers;
        bool axis, invert;
        int direct=-1, candidate=-1, pendingModifier=-1;

        static void Expect(bool ok,string message) { if (!ok) throw new Exception(message); }
        static void Main()
        {
            var p=new Player();
            var k=p.controllers.Keyboard;
            var choices=new List<Controller> { DeviceAt(p,0) };
            Expect(PreferredDevice(choices,null)==k,"Keyboard default without joystick");
            Expect(PreferredDevice(choices,p.controllers.Mouse)==k,"Mouse excluded");
            var stick=new Joystick();
            p.controllers.Joysticks.Add(stick);
            choices.Add(DeviceAt(p,1));
            Expect(PreferredDevice(choices,null)==k && PreferredDevice(choices,stick)==stick,"Hot plug");
            p.controllers.Joysticks.Clear();
            choices.Remove(stick);
            Expect(PreferredDevice(choices,stick)==k,"Unplug fallback");
            var a=new Plugin { editing=k };
            var ctrl=new Key(KeyCode.LeftControl);
            k.down=k.held=new[]{ctrl};
            a.CaptureKey(k);
            Expect(a.candidate<0,"Wait for second key");
            k.down=new[]{new Key(KeyCode.K)};
            k.held=new[]{ctrl,k.down[0]};
            a.CaptureKey(k);
            Expect(a.WriteBinding(),"Keyboard chord and negative direction");
            var mod=new Plugin {editing=k,direct=5};
            mod.CaptureKey(k);
            var inputs=ModInput.Decode("",mod.candidate);
            Expect(inputs.Count==1 && !inputs[0].Active(k,false),"Legacy plain key ignores chord");
            inputs.Add(new ModInput(mod.candidate,mod.modifiers));
            inputs=ModInput.Decode(ModInput.Encode(inputs),-1);
            Expect(inputs.Count==2 && inputs[1].Active(k,false),"Mod shortcut capture and reload");
            k.down=new Key[0];
            Expect(!inputs[1].Active(k,false) && inputs[1].Active(k,true),"Tap versus hold");
            inputs.RemoveAll(b=>b.Matches(mod.candidate,mod.modifiers));
            k.held=k.down=new[]{new Key(KeyCode.K)};
            Expect(inputs.Count==1 && inputs[0].Active(k,false),"Remove chord preserves plain key");
            inputs.Clear();
            Expect(ModInput.Decode(ModInput.Encode(inputs),mod.candidate).Count==0,"Removed legacy binding stays removed");
            Expect(new ModInput(3,ModifierKeyFlags.None).Active(stick,true),"Mod joystick hold");
            a.replacing=a.target;
            Expect(a.WriteBinding(),"Keyboard replace");
            k.down=k.held=new Key[0];
            a.candidate=-1;
            a.CaptureKey(k);
            Expect(a.candidate==ctrl.elementIdentifierId,"Standalone modifier");
            a.editing=stick; a.replacing=null; a.candidate=3;
            Expect(a.WriteBinding(),"Joystick button");
            a.replacing=a.target; a.axis=a.invert=true; a.candidate=5;
            Expect(a.WriteBinding(),"Joystick axis replacement and inversion");
            a.map.current=false;
            Expect(!a.WriteBinding(),"Reject stale mapping");
            Console.WriteLine("Keyboard-only, mouse exclusion and joystick checks passed.");
        }
    }
}
