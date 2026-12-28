using System;
using System.Collections.Generic;
using System.IO;
using BepInEx;
using Rewired;
using UnityEngine;

namespace NoHotas
{
    public sealed partial class Plugin
    {
        static string BackupPath { get { return Path.Combine(Paths.ConfigPath,"NO-HOTAS-all.json"); } }

        [Serializable] sealed class Bundle
        {
            public int format=1;
            public List<DeviceData> devices=new List<DeviceData>();
        }
        [Serializable] sealed class DeviceData
        {
            public string key,hardware,advanced;
            public List<SlotData> slots=new List<SlotData>();
            public List<MapData> maps=new List<MapData>();
        }
        [Serializable] sealed class SlotData
        {
            public string name,inputs;
            public int id;
            public bool tap;
        }
        [Serializable] sealed class MapData
        {
            public int category,layout;
            public List<Assignment> entries=new List<Assignment>();
        }
        [Serializable] sealed class Assignment
        {
            public string action;
            public int id,element,flags;
            public ControllerElementType type;
            public Pole pole;
            public AxisRange range;
            public bool invert,enabled;
        }

        static string Hardware(Controller d) { return d is Keyboard ? "Keyboard" : d.hardwareIdentifier??d.name; }

        Bundle ExportData()
        {
            var bundle=new Bundle();
            foreach (var d in available)
            {
                var data=new DeviceData {key=DeviceKey(d),hardware=Hardware(d),advanced=JsonUtility.ToJson(Book(d))};
                var mods=ModMaps(d);
                for (int i=0;i<Names.Count;i++)
                    data.slots.Add(new SlotData {name=Names[i],id=i<=AirbrakeSlot ? DirectId(d,i) : -1,
                        tap=i<AirbrakeSlot && tapModes[d][i].Value,
                        inputs=i>AirbrakeSlot ? ModInput.Encode(mods[i].inputs) : ""});
                foreach (var m in Pilot.controllers.maps.GetMaps(d))
                {
                    var saved=new MapData {category=m.categoryId,layout=m.layoutId};
                    CopyEntries(saved,m);
                    data.maps.Add(saved);
                }
                bundle.devices.Add(data);
            }
            return bundle;
        }

        static void CopyEntries(MapData saved,ControllerMap m)
        {
            saved.entries.Clear();
            foreach (var e in m.AllMaps)
            {
                var a=ReInput.mapping.GetAction(e.actionId);
                if (a==null || !a.userAssignable) continue;
                saved.entries.Add(new Assignment {action=a.name,id=a.id,element=e.elementIdentifierId,
                    flags=(int)e.modifierKeyFlags,type=e.elementType,pole=e.axisContribution,range=e.axisRange,
                    invert=e.invert,enabled=e.enabled});
            }
        }

        void ResetAll()
        {
            var bundle=ExportData();
            foreach (var data in bundle.devices)
            {
                var d=connected[data.key];
                var p=JsonUtility.FromJson<Profiles>(data.advanced);
                p.items[0]=new Setup();
                data.advanced=JsonUtility.ToJson(p);
                foreach (var slot in data.slots)
                {
                    slot.id=-1;
                    slot.tap=false;
                    slot.inputs="-";
                    if (d is Keyboard && slot.name==Names[AirbrakeSlot])
                    {
                        var key=((Keyboard)d).GetElementIdentifierByKeyCode(KeyCode.Backslash);
                        if (key!=null) slot.id=key.id;
                    }
                }
                foreach (var m in Pilot.controllers.maps.GetMaps(d))
                {
                    var defaults=Defaults(d,m);
                    Require(defaults!=null,"No factory map for "+DeviceName(d)+". Reset cancelled.");
                    CopyEntries(data.maps.Find(x=>x.category==m.categoryId && x.layout==m.layoutId),defaults);
                }
            }
            ApplyBundle(bundle,"Reset shared controls");
        }

        static void Require(bool ok,string message)
        {
            if (!ok) throw new InvalidDataException(message);
        }

        static Snapshot ValidateMap(Controller d,ControllerMap m,MapData data)
        {
            Require(data.entries!=null && data.entries.Count<=4096,"Invalid map size");
            var snap=new Snapshot();
            foreach (var e in m.AllMaps)
            {
                var a=ReInput.mapping.GetAction(e.actionId);
                if (a==null || !a.userAssignable) Append(snap,d,e);
            }
            foreach (var e in data.entries)
            {
                Require(e!=null && e.id>=0 && e.element>=0,"Missing map entry");
                var a=ReInput.mapping.GetAction(e.id);
                Require(a!=null && a.userAssignable && a.name==e.action,"Action changed: "+e.action);
                bool button=e.type==ControllerElementType.Button;
                Require(button ? d.GetButtonIndexById(e.element)>=0 :
                    e.type==ControllerElementType.Axis && d is Joystick && ((Joystick)d).GetAxisIndexById(e.element)>=0,
                    "Missing input: "+e.action);
                Require(Enum.IsDefined(typeof(Pole),e.pole) && Enum.IsDefined(typeof(AxisRange),e.range) &&
                    e.flags>=0 && e.flags<256 && (d is Keyboard || e.flags==0),"Invalid direction or shortcut");
                var key=d is Keyboard ? ((Keyboard)d).GetKeyCodeById(e.element) : KeyCode.None;
                Require(!(d is Keyboard) || key!=KeyCode.None,"Missing key");
                snap.bindings.Add(new ElementAssignment(d.type,e.type,e.element,e.range,key,
                    (ModifierKeyFlags)e.flags,e.id,e.pole,e.invert));
                snap.enabled.Add(e.enabled);
            }
            return snap;
        }

        sealed class Change
        {
            public Controller device;
            public Snapshot local,previous;
            public Dictionary<ControllerMap,Snapshot> next=new Dictionary<ControllerMap,Snapshot>();
            public Dictionary<ControllerMap,Snapshot> old=new Dictionary<ControllerMap,Snapshot>();
        }

        List<Change> Prepare(Bundle bundle)
        {
            Require(bundle!=null && bundle.format==1 && bundle.devices!=null && bundle.devices.Count==available.Count,
                "Connect the same devices used for export.");
            var changes=new List<Change>();
            var seen=new HashSet<Controller>();
            foreach (var data in bundle.devices)
            {
                Controller d;
                Require(data!=null && !String.IsNullOrEmpty(data.key),"Missing device");
                Require(connected.TryGetValue(data.key,out d) && seen.Add(d) && Hardware(d)==data.hardware,
                    "Missing or changed device: "+data.hardware);
                editing=d;
                map=null;
                var change=new Change {device=d,previous=SnapshotNow(),local=SnapshotNow()};
                change.local.profiles=JsonUtility.ToJson(ParseBook(data.advanced,d,true));
                // Older backups predate the optional display shortcut. SnapshotNow
                // preserves its current assignment when that one slot is absent.
                Require(data.slots!=null && (data.slots.Count==Names.Count ||
                    (data.slots.Count==Names.Count-1 && Names.Contains("Airbrake HUD") &&
                    !data.slots.Exists(s=>s!=null && s.name=="Airbrake HUD"))),"Installed mod actions differ.");
                var slots=new HashSet<int>();
                foreach (var slot in data.slots)
                {
                    Require(slot!=null,"Missing action");
                    int i=Names.IndexOf(slot.name);
                    Require(i>=0 && slots.Add(i),"Unknown or duplicate action: "+slot.name);
                    if (i<=AirbrakeSlot)
                    {
                        Require(slot.id==-1 || (slot.id>=0 && d.GetButtonIndexById(slot.id)>=0),"Missing direct button");
                        change.local.ids[i]=slot.id;
                        if (i<AirbrakeSlot) change.local.taps[i]=slot.tap;
                    }
                    else
                    {
                        Require(!String.IsNullOrEmpty(slot.inputs) && slot.inputs.Length<=8192,"Invalid mod input list");
                        var inputs=ModInput.Decode(slot.inputs,-1);
                        Require(ModInput.Encode(inputs)==slot.inputs,"Malformed mod shortcut");
                        foreach (var input in inputs)
                            Require(d.GetButtonIndexById(input.id)>=0 && (d is Keyboard || input.flags==ModifierKeyFlags.None),
                                "Missing mod button");
                        change.local.mods[i]=inputs;
                    }
                }
                Require(data.maps!=null && data.maps.Count==Maps.Count,"Controller maps changed.");
                foreach (var saved in data.maps)
                {
                    ControllerMap found=null;
                    Require(saved!=null,"Missing map");
                    foreach (var m in Maps)
                        if (m.categoryId==saved.category && m.layoutId==saved.layout) found=m;
                    Require(found!=null && !change.next.ContainsKey(found),"Unknown or duplicate layout");
                    change.next.Add(found,ValidateMap(d,found,saved));
                    var old=new Snapshot();
                    foreach (var e in found.AllMaps) Append(old,d,e);
                    change.old.Add(found,old);
                }
                changes.Add(change);
            }
            return changes;
        }

        static void WriteBundle(string path,Bundle bundle)
        {
            var json=JsonUtility.ToJson(bundle,true);
            Require(System.Text.Encoding.UTF8.GetByteCount(json)<=8388608,"Configuration exceeds 8 MB");
            File.WriteAllText(path+".tmp",json);
            if (File.Exists(path)) File.Replace(path+".tmp",path,path+".bak");
            else File.Move(path+".tmp",path);
        }

        void ApplyChange(Change change,bool rollback)
        {
            editing=change.device;
            map=null;
            foreach (var pair in rollback ? change.old : change.next) RestoreMap(pair.Key,pair.Value);
            Restore(rollback ? change.previous : change.local);
        }

        void ImportAll()
        {
            Require(new FileInfo(BackupPath).Length<=8388608,"Configuration exceeds 8 MB");
            ApplyBundle(JsonUtility.FromJson<Bundle>(File.ReadAllText(BackupPath)),"Imported all devices");
        }

        void ApplyBundle(Bundle bundle,string message)
        {
            var device=editing;
            var selectedMap=map;
            var selectedScope=scope;
            bool save=Config.SaveOnConfigSet;
            try
            {
                var changes=Prepare(bundle);
                WriteBundle(BackupPath+".before",ExportData());
                Config.SaveOnConfigSet=false;
                int applied=0;
                try
                {
                    foreach (var change in changes) { applied++; ApplyChange(change,false); }
                    Config.Save();
                    if (ReInput.userDataStore!=null)
                        foreach (var d in available) ReInput.userDataStore.SaveControllerData(Pilot.id,d.type,d.id);
                }
                catch
                {
                    for (int i=applied-1;i>=0;i--)
                        try
                        {
                            ApplyChange(changes[i],true);
                            if (ReInput.userDataStore!=null) ReInput.userDataStore.SaveControllerData(Pilot.id,editing.type,editing.id);
                        }
                        catch (Exception ex) { Logger.LogError(ex); }
                    Config.Save();
                    throw;
                }
                undo.Clear(); redo.Clear();
                selectedScope="";
                status=message+(ReInput.userDataStore==null ? ". Native changes are session only." : ". Backup: NO-HOTAS-all.json.before");
            }
            finally
            {
                editing=device; map=selectedMap; scope=selectedScope;
                Config.SaveOnConfigSet=save;
            }
        }
    }
}
