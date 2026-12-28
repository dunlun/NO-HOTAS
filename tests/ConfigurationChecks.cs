// Exercise the real bundle planner, file I/O and rollback without a Unity player.
using System;
using System.IO;
using System.Collections.Generic;
using System.Web.Script.Serialization;
using Rewired;
using UnityEngine;

namespace BepInEx
{
    static class Paths { public static string ConfigPath; }
}
namespace UnityEngine
{
    enum KeyCode { None,Backslash }
    static class JsonUtility
    {
        public static string ToJson(object value,bool pretty=false) { return new JavaScriptSerializer().Serialize(value); }
        public static T FromJson<T>(string text) { return new JavaScriptSerializer().Deserialize<T>(text); }
    }
}
namespace Rewired
{
    enum ControllerElementType { Button,Axis }
    enum ModifierKeyFlags { None }
    enum Pole { Positive }
    enum AxisRange { Full }
    class Controller
    {
        public string name,hardwareIdentifier="test";
        public int type=1,id=0;
        public int GetButtonIndexById(int button) { return button>=0 && button<10 ? button : -1; }
    }
    class Joystick:Controller { public int GetAxisIndexById(int id) { return id; } }
    class Keyboard:Controller
    {
        public Keyboard GetElementIdentifierByKeyCode(KeyCode key) { return this; }
        public KeyCode GetKeyCodeById(int element) { return KeyCode.Backslash; }
    }
    class ControllerMap
    {
        public int categoryId=1,layoutId=0;
        public List<ActionElementMap> AllMaps=new List<ActionElementMap>();
    }
    class ActionElementMap
    {
        public int actionId=1,elementIdentifierId;
        public ModifierKeyFlags modifierKeyFlags=0;
        public ControllerElementType elementType=0;
        public Pole axisContribution=0;
        public AxisRange axisRange=0;
        public bool invert=false,enabled=true;
    }
    class ElementAssignment
    {
        public int element;
        public ElementAssignment(int type,ControllerElementType t,int id,AxisRange range,KeyCode key,ModifierKeyFlags flags,
            int action,Pole pole,bool invert) { element=id; }
    }
    class ReInput
    {
        public static ReInput mapping=new ReInput(),userDataStore=mapping;
        public bool userAssignable=true;
        public int id=1;
        public string name="Gear";
        public ReInput GetAction(int id) { return id==1 ? this : null; }
        public void SaveControllerData(int player,int type,int id) {}
    }
}
namespace NoHotas
{
    public sealed partial class Plugin
    {
        const int AirbrakeSlot=0;
        readonly List<string> Names=new List<string>{"Airbrake","Extra","Airbrake HUD","Mod:example:Keys:Open"};
        readonly List<Controller> available=new List<Controller>();
        readonly Dictionary<string,Controller> connected=new Dictionary<string,Controller>();
        readonly Dictionary<Controller,int> buttons=new Dictionary<Controller,int>();
        readonly Dictionary<Controller,List<ControllerMap>> mapsByDevice=new Dictionary<Controller,List<ControllerMap>>();
        Controller editing;
        ControllerMap map;
        string scope="",status;
        readonly List<int> undo=new List<int>(),redo=new List<int>();
        bool SaveOnConfigSet=true;
        int id=0;
        bool fail;
        Plugin Config { get { return this; } }
        Plugin Pilot { get { return this; } }
        Plugin controllers { get { return this; } }
        Plugin maps { get { return this; } }
        Plugin Logger { get { return this; } }
        void LogError(Exception e) { throw e; }
        void Save() {}
        List<ControllerMap> Maps { get { return GetMaps(editing); } }
        List<ControllerMap> GetMaps(Controller d) { return mapsByDevice[d]; }
        static string DeviceName(Controller d) { return d.name; }
        static string DeviceKey(Controller d) { return d.name; }
        int DirectId(Controller d,int slot) { return buttons[d]; }
        Profiles Book(Controller d) { return new Profiles(); }
        Profiles ParseBook(string text,Controller d,bool import) { return JsonUtility.FromJson<Profiles>(text); }
        class Mode { public bool Value=false; }
        Dictionary<Controller,Mode[]> tapModes=new Dictionary<Controller,Mode[]>();
        class ModInput
        {
            public int id=2;
            public ModifierKeyFlags flags=0;
            public static string Encode(List<ModInput> inputs) { return inputs.Count==0 ? "-" : "2:0"; }
            public static List<ModInput> Decode(string s,int legacy) { return s=="-" ? new List<ModInput>() : new List<ModInput>{new ModInput()}; }
        }
        class ModMap { public List<ModInput> inputs=new List<ModInput>{new ModInput()}; }
        ModMap[] ModMaps(Controller d) { return new[]{null,new ModMap(),new ModMap(),new ModMap()}; }
        class Snapshot
        {
            public string profiles;
            public int[] ids=new int[1];
            public bool[] taps=new bool[1];
            public List<ModInput>[] mods=new List<ModInput>[4];
            public List<ElementAssignment> bindings=new List<ElementAssignment>();
            public List<bool> enabled=new List<bool>();
        }
        Snapshot SnapshotNow() { return new Snapshot {ids=new[]{buttons[editing]}}; }
        static void Append(Snapshot s,Controller d,ActionElementMap e)
        {
            s.bindings.Add(new ElementAssignment(1,0,e.elementIdentifierId,0,0,0,1,0,false));
        }
        static ControllerMap Defaults(Controller d,ControllerMap active) { return new ControllerMap(); }
        void RestoreMap(ControllerMap target,Snapshot snap)
        {
            target.AllMaps.Clear();
            foreach (var e in snap.bindings) target.AllMaps.Add(new ActionElementMap {elementIdentifierId=e.element});
        }
        void Restore(Snapshot snap)
        {
            buttons[editing]=snap.ids[0];
            if (fail && editing==available[1]) { fail=false; throw new IOException("Simulated failure"); }
        }
        static void Main()
        {
            BepInEx.Paths.ConfigPath=Directory.CreateDirectory(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,
                "config-test-"+Guid.NewGuid().ToString("N"))).FullName;
            try { new Plugin().Run(); }
            finally { Directory.Delete(BepInEx.Paths.ConfigPath,true); }
        }
        void Run()
        {
            foreach (var d in new Controller[]{new Keyboard {name="Keyboard"},new Joystick {name="Throttle"}})
            {
                available.Add(d); connected.Add(d.name,d);
                buttons[d]=3;
                mapsByDevice[d]=new List<ControllerMap>{new ControllerMap {AllMaps={new ActionElementMap {elementIdentifierId=2}}}};
            }
            editing=available[0];
            map=Maps[0];
            var selected=map;
            var saved=ExportData();
            foreach (var d in saved.devices) d.slots.RemoveAll(s=>s.name=="Airbrake HUD" || s.name.StartsWith("Mod:"));
            WriteBundle(BackupPath,saved);
            var invalid=ExportData();
            invalid.devices[0].slots.RemoveAll(s=>s.name=="Extra");
            try { ApplyBundle(invalid,""); throw new Exception("Missing mod action accepted"); }
            catch (InvalidDataException) {}
            foreach (var d in available) { buttons[d]=7; GetMaps(d)[0].AllMaps[0].elementIdentifierId=8; }
            saved.devices[1].maps[0].entries[0].element=100;
            try { ApplyBundle(saved,""); throw new Exception("Invalid import accepted"); }
            catch (InvalidDataException) {}
            Require(buttons[available[0]]==7 && map==selected,"Validation changed live settings");
            fail=true;
            try { ImportAll(); throw new Exception("Expected rollback"); }
            catch (IOException e) { Require(e.Message=="Simulated failure","Unexpected file error"); }
            foreach (var d in available)
                Require(buttons[d]==7 && GetMaps(d)[0].AllMaps[0].elementIdentifierId==8,"Rollback failed");
            ImportAll();
            foreach (var d in available)
                Require(buttons[d]==3 && GetMaps(d)[0].AllMaps[0].elementIdentifierId==2,"Round trip failed");
            ResetAll();
            Require(buttons[available[1]]==-1 && Maps[0].AllMaps.Count==0 && map==selected &&
                File.Exists(BackupPath+".before") && SaveOnConfigSet,"Reset or backup failed");
            Console.WriteLine(status+" Bundle validation, restore, rollback and reset checks passed.");
        }
    }
}
