// Exercise the real device selection, key capture and map writer without Unity.
using System;
using System.Collections.Generic;
using Rewired;
using UnityEngine;

namespace UnityEngine
{
    enum KeyCode { None, LeftControl, K }
}
namespace Rewired
{
    enum Pole { Positive, Negative }
    enum ModifierKeyFlags { None, Control }
    enum ControllerElementType { Button, Axis }
    enum AxisRange { Full, Negative }
    class Controller {}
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
        public bool GetButtonById(int id) { return Array.Exists(held,k=>k.elementIdentifierId==id); }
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
            var m=p.controllers.Mouse;
            var choices=new List<Controller> { DeviceAt(p,0), DeviceAt(p,1) };
            Expect(PreferredDevice(p,choices,null)==k,"Keyboard default without joystick");
            Expect(PreferredDevice(p,choices,m)==m,"Mouse selection");
            var stick=new Joystick();
            p.controllers.Joysticks.Add(stick);
            choices.Add(DeviceAt(p,2));
            Expect(PreferredDevice(p,choices,null)==stick && PreferredDevice(p,choices,k)==k,"Hot plug");
            p.controllers.Joysticks.Clear();
            choices.Remove(stick);
            Expect(PreferredDevice(p,choices,stick)==k,"Unplug fallback");
            var a=new Plugin { editing=k };
            var ctrl=new Key(KeyCode.LeftControl);
            k.down=k.held=new[]{ctrl};
            a.CaptureKey(k);
            Expect(a.candidate<0,"Wait for second key");
            k.down=new[]{new Key(KeyCode.K)};
            k.held=new[]{ctrl,k.down[0]};
            a.CaptureKey(k);
            Expect(a.WriteBinding(),"Keyboard chord and negative direction");
            a.replacing=a.target;
            Expect(a.WriteBinding(),"Keyboard replace");
            k.down=k.held=new Key[0];
            a.candidate=-1;
            a.CaptureKey(k);
            Expect(a.candidate==ctrl.elementIdentifierId,"Standalone modifier");
            a.editing=m; a.replacing=null; a.candidate=3;
            Expect(a.WriteBinding(),"Mouse button");
            a.replacing=a.target; a.axis=a.invert=true; a.candidate=5;
            Expect(a.WriteBinding(),"Mouse axis replacement and inversion");
            a.map.current=false;
            Expect(!a.WriteBinding(),"Reject stale mapping");
            Console.WriteLine("Keyboard, mouse, hot plug and no-joystick checks passed.");
        }
    }
}
