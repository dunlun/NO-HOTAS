using System;
using System.Collections.Generic;
using System.IO;
using BepInEx;
using BepInEx.Configuration;
using Rewired;
using UnityEngine;

namespace NoHotas
{
    public sealed partial class Plugin
    {
        readonly Dictionary<Controller,Profiles> books=new Dictionary<Controller,Profiles>();
        readonly Dictionary<Controller,ConfigEntry<string>> storage=new Dictionary<Controller,ConfigEntry<string>>();
        string scope="";
        string TransferPath { get { return Path.Combine(Paths.ConfigPath,"NO-HOTAS-"+editing.type+".json"); } }
        Setup Current { get { return Book(editing).For(scope); } }

        Profiles Book(Controller d)
        {
            Profiles p;
            if (books.TryGetValue(d,out p)) return p;
            var entry=Config.Bind(DeviceKey(d),"AdvancedProfiles","", "Advanced bindings and flight axis tuning. Use the in-game editor.");
            storage[d]=entry;
            p=new Profiles();
            if (!String.IsNullOrEmpty(entry.Value))
            {
                try { p=ParseBook(entry.Value,d,false); }
                catch (Exception ex) { Logger.LogWarning("Invalid profile for "+d.name+": "+ex.Message); }
            }
            books[d]=p;
            return p;
        }

        Profiles ParseBook(string json,Controller d,bool importing)
        {
            if (String.IsNullOrEmpty(json) || json.Length>524288) throw new InvalidDataException("Profile size invalid");
            var p=JsonUtility.FromJson<Profiles>(json);
            if (p==null || p.version!=1 || p.items==null || p.items.Count<1 || p.items.Count>64 ||
                p.items[0]==null || p.items[0].aircraft!="") throw new InvalidDataException("Expected version 1 and a default profile");
            var models=new HashSet<string>();
            foreach (var s in p.items)
            {
                if (s==null || s.aircraft==null || s.aircraft.Length>128 || !models.Add(s.aircraft) ||
                    s.buttons==null || s.buttons.Count>128 || s.axes==null || s.axes.Count>FlightAxes.Length)
                    throw new InvalidDataException("Invalid aircraft profile");
                var axisNames=new HashSet<string>();
                foreach (var t in s.axes)
                    if (t==null || !t.Valid() || !axisNames.Add(t.action) || Array.IndexOf(FlightAxes,t.action)<0 ||
                        !(d is Joystick) || (importing && ((Joystick)d).GetAxisIndexById(t.element)<0))
                        throw new InvalidDataException("Unknown axis or invalid tuning");
                for (int i=0;i<s.buttons.Count;i++)
                {
                    var b=s.buttons[i];
                    if (b==null || String.IsNullOrEmpty(b.action) || b.action.Length>160 ||
                        !Enum.IsDefined(typeof(Gesture),b.gesture) || b.shift< -1 || b.button<0 ||
                        !AllowedMode(b.action,b.gesture) ||
                        (importing && (d.GetButtonIndexById(b.button)<0 ||
                        (!Names.Contains(b.action) && Array.IndexOf(FlightButtons,b.action)<0))))
                        throw new InvalidDataException("Unsupported button or action");
                    if (b.shift<0 || b.shiftDevice==null || b.shiftDevice==DeviceKey(d)) b.shiftDevice="";
                    var source=ShiftSource(d,b);
                    if (b.shiftDevice.Length>1024 || (b.shift==b.button && source==d) ||
                        (importing && b.shift>=0 && (source==null || source.GetButtonIndexById(b.shift)<0)))
                        throw new InvalidDataException("Invalid or disconnected modifier");
                    for (int k=0;k<i;k++) if (b.SameInput(s.buttons[k])) throw new InvalidDataException("Conflicting advanced inputs");
                }
            }
            return p;
        }

        void Store()
        {
            ResetPilot();
            storage[editing].Value=JsonUtility.ToJson(Book(editing));
        }

        static bool AllowedMode(string action,Gesture mode)
        {
            if (action=="Fire") return mode==Gesture.Hold || mode==Gesture.Long;
            if (mode!=Gesture.Toggle) return true;
            return action=="Brake" || action=="Airbrake" || action=="Free Look" || action=="Axis Modifier" || action=="ECM";
        }

        // Per-device undo history is scoped to the current map.
        sealed class Snapshot
        {
            public string profiles;
            public int[] ids;
            public List<ModInput>[] mods;
            public bool[] taps;
            public readonly List<ElementAssignment> bindings=new List<ElementAssignment>();
            public readonly List<bool> enabled=new List<bool>();
            public string mapKey;
        }
        readonly List<Snapshot> undo=new List<Snapshot>(), redo=new List<Snapshot>();

        Snapshot SnapshotNow()
        {
            Buttons(editing);
            var snap=new Snapshot { profiles=JsonUtility.ToJson(Book(editing)), ids=new int[AirbrakeSlot+1],
                taps=new bool[AirbrakeSlot],mods=new List<ModInput>[Names.Count] };
            for (int i=0;i<=AirbrakeSlot;i++) snap.ids[i]=DirectId(editing,i);
            var mods=ModMaps(editing);
            for (int i=AirbrakeSlot+1;i<mods.Length;i++) snap.mods[i]=new List<ModInput>(mods[i].inputs);
            for (int i=0;i<AirbrakeSlot;i++) snap.taps[i]=tapModes[editing][i].Value;
            if (map!=null)
            {
                snap.mapKey=map.ToJsonString();
                foreach (var e in map.AllMaps) Append(snap,editing,e);
            }
            return snap;
        }

        static void Append(Snapshot snap,Controller d,ActionElementMap e)
        {
            snap.bindings.Add(new ElementAssignment(d.type,e.elementType,e.elementIdentifierId,
                e.axisRange,e.keyCode,e.modifierKeyFlags,e.actionId,e.axisContribution,e.invert));
            snap.enabled.Add(e.enabled);
        }

        void Remember(Snapshot snap)
        {
            undo.Add(snap);
            if (undo.Count>24) undo.RemoveAt(0);
            redo.Clear();
        }

        void RestoreMap(Snapshot snap) { RestoreMap(map,snap); }

        static void RestoreMap(ControllerMap destination,Snapshot snap)
        {
            destination.ClearElementMaps();
            for (int i=0;i<snap.bindings.Count;i++)
            {
                ActionElementMap e;
                if (!destination.CreateElementMap(snap.bindings[i],out e)) throw new InvalidOperationException("Could not restore a mapping");
                e.enabled=snap.enabled[i];
            }
        }

        void Restore(Snapshot snap)
        {
            var p=ParseBook(snap.profiles,editing,false);
            if (map!=null && snap.mapKey!=map.ToJsonString()) { RestoreMap(snap); SaveMap(); }
            for (int i=0;i<=AirbrakeSlot;i++)
                if (snap.ids[i]!=DirectId(editing,i)) AssignDirect(i,snap.ids[i]);
            var mods=ModMaps(editing);
            for (int i=AirbrakeSlot+1;i<mods.Length;i++)
            {
                if (ModInput.Encode(mods[i].inputs)==ModInput.Encode(snap.mods[i])) continue;
                mods[i].inputs=new List<ModInput>(snap.mods[i]);
                mods[i].Save();
            }
            for (int i=0;i<AirbrakeSlot;i++) tapModes[editing][i].Value=snap.taps[i];
            books[editing]=p;
            scope=p.For(scope).aircraft;
            Store();
        }

        void History(bool forward)
        {
            var from=forward ? redo : undo;
            var to=forward ? undo : redo;
            if (from.Count==0) { status="No edits for this device and map."; return; }
            var current=SnapshotNow();
            try { Restore(from[from.Count-1]); }
            catch { Restore(current); throw; }
            from.RemoveAt(from.Count-1);
            to.Add(current);
            status=forward ? "Edit redone." : "Edit undone.";
        }

        void RemoveConflicts(int element,ActionElementMap keep,ModifierKeyFlags chord)
        {
            if (map!=null)
                for (int i=map.AllMaps.Count-1;i>=0;i--)
                {
                    var e=map.AllMaps[i];
                    if ((keep==null || e.id!=keep.id) && e.elementIdentifierId==element && e.modifierKeyFlags==chord &&
                        !map.DeleteElementMap(e.id)) throw new InvalidOperationException("Cannot clear conflict");
                }
            var mods=ModMaps(editing);
            for (int i=AirbrakeSlot+1;i<mods.Length;i++)
                if (mods[i].inputs.RemoveAll(b=>b!=replacingMod && b.Matches(element,chord))>0) mods[i].Save();
            if (chord!=ModifierKeyFlags.None) return;
            for (int i=0;i<=AirbrakeSlot;i++) if (DirectId(editing,i)==element) AssignDirect(i,-1);
        }
    }
}
