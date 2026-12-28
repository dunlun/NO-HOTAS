using System;
using System.Collections.Generic;
using System.IO;
using Rewired;
using UnityEngine;

namespace NoHotas
{
    public sealed partial class Plugin
    {
        int ActionGroup(string name)
        {
            int i=Names.IndexOf(name);
            if (i>=0) return i<AirbrakeSlot ? 0 : (i==AirbrakeSlot || i==brakeHudSlot) ? 1 : 6;
            if (name=="Gear up" || name=="Gear down") return 1;
            return Group(name);
        }

        void ReturnToTable()
        {
            float offset=scrollTop;
            LeaveAdvanced();
            scrollTop=offset;
        }

        void ModeButton(RectTransform row,string action,int element,Action remove,float x=.75f,float width=.125f)
        {
            if (!Names.Contains(action) && Array.IndexOf(FlightButtons,action)<0) return;
            // Keep the game's timed auto-hover query and the original binding together.
            if (action=="Flight Assist") { element=-1; remove=null; }
            ButtonCell(row,element<0 ? "+ Mode" : "Mode",x,0,width,1,delegate {
                advanced=fromTable=true;
                draft=new Binding {action=action,button=element};
                convert=remove;
                if (action=="Airbrake") SetBrakeGesture(draft);
                else if (Names.IndexOf(action)>=0 && Names.IndexOf(action)<AirbrakeSlot && tapModes[editing][Names.IndexOf(action)].Value)
                    draft.gesture=Gesture.Tap;
                status=element<0 ? "Add an advanced binding for flight." : "Apply moves this assignment to advanced flight controls. Back cancels.";
                if (element<0) Pick(action,false,id=>draft.button=id);
            });
        }

        void GestureRow(RectTransform r,Binding b)
        {
            Caption(r,DisplayAction(b.action),0,0,.4f,1);
            Action edit=delegate {
                advanced=fromTable=true;
                original=b;
                draft=JsonUtility.FromJson<Binding>(JsonUtility.ToJson(b));
                status="Edit the advanced flight binding.";
            };
            ButtonCell(r,ChordLabel(b),.4f,0,.35f,1,edit);
            ButtonCell(r,b.gesture.ToString(),.75f,0,.125f,1,edit,true);
            ButtonCell(r,"Remove",.875f,0,.125f,1,()=>Edit(()=>Current.buttons.Remove(b)));
        }

        void MonitorButtons(List<Action<RectTransform>> rows)
        {
            int columns=editing is Keyboard ? 8 : 6;
            var buttons=editing.ButtonElementIdentifiers;
            for (int i=0;i<buttons.Count;i+=columns)
            {
                int start=i;
                rows.Add(r=>{
                    for (int j=0;j<columns && start+j<buttons.Count;j++)
                    {
                        int id=buttons[start+j].id;
                        var cell=ButtonCell(r,Label(editing,id),j/(float)columns,0,1f/columns,1,()=>Find(id));
                        live.Add(()=>cell.color=Physical(editing,id) ? Color.yellow : Color.white);
                    }
                });
            }
        }

        void Confirm(string name,Action apply)
        {
            if (confirmation!=name)
            {
                confirmation=name;
                status="Click again to confirm: "+name;
                return;
            }
            confirmation=null;
            apply();
        }

        void ToolsView()
        {
            ButtonCell(body,"Export all",0,.14f,.22f,.07f,delegate {
                confirmation=null;
                var bundle=ExportData();
                WriteBundle(BackupPath,bundle);
                status="Exported "+bundle.devices.Count+" devices to BepInEx/config/NO-HOTAS-all.json";
            });
            ButtonCell(body,"Import all",.22f,.14f,.22f,.07f,()=>Confirm("Import all connected devices",ImportAll));
            ButtonCell(body,"Reset category",.44f,.14f,.28f,.07f,()=>Confirm("Reset "+Categories[category]+" on this map",()=>ResetSelected(null)));
            ButtonCell(body,"Reset all",.72f,.14f,.28f,.07f,()=>Confirm("Reset all devices and maps",ResetAll));
            Caption(body,"Shared inputs across devices, then action resets for "+Categories[category]+".",0,.215f,1,.075f);
            var rows=new List<Action<RectTransform>>();
            AddConflicts(rows);
            var actions=new List<string>();
            foreach (var a in ReInput.mapping.UserAssignableActions)
                if (ActionGroup(a.name)==category) actions.Add(a.name);
            foreach (var name in Names)
                if (ActionGroup(name)==category && !actions.Contains(name)) actions.Add(name);
            foreach (var b in Current.buttons)
                if (ActionGroup(b.action)==category && !actions.Contains(b.action)) actions.Add(b.action);
            foreach (var item in actions)
            {
                string action=item;
                rows.Add(r=>{
                    Caption(r,DisplayAction(action),0,0,.68f,1);
                    ButtonCell(r,"Reset action",.68f,0,.32f,1,()=>Confirm("Reset "+DisplayAction(action),()=>ResetSelected(action)));
                });
            }
            Table(rows);
        }

        void AddConflicts(List<Action<RectTransform>> rows)
        {
            var axes=new Dictionary<string,string>();
            foreach (var item in available)
            {
                var d=item;
                var uses=new Dictionary<string,List<string>>();
                Action<string,string> add=(key,name)=>{
                    List<string> list;
                    if (!uses.TryGetValue(key,out list)) uses[key]=list=new List<string>();
                    list.Add(name);
                };
                foreach (var m in Pilot.controllers.maps.GetMaps(d))
                    if (m.enabled) foreach (var e in m.AllMaps)
                        if (e.enabled) add(e.elementIdentifierId+":"+e.modifierKeyFlags,ActionName(e.actionId));
                for (int i=0;i<=AirbrakeSlot;i++)
                {
                    int id=DirectId(d,i);
                    if (id>=0) add(id+":"+ModifierKeyFlags.None,Names[i]);
                }
                var mods=ModMaps(d);
                for (int i=AirbrakeSlot+1;i<mods.Length;i++)
                    foreach (var input in mods[i].inputs) add(input.id+":"+input.flags,DisplayAction(Names[i]));
                var profile=Book(d).For(scope);
                var layers=new HashSet<int>();
                foreach (var b in profile.buttons)
                {
                    var source=ShiftSource(d,b);
                    if (source==null) WarningRow(rows,DeviceName(d)+": "+DisplayAction(b.action)+" modifier disconnected");
                    else if (b.shift>=0)
                    {
                        var shared=Uses(source,b.shift);
                        if (shared.Count>0) WarningRow(rows,DeviceName(source)+" modifier for "+DisplayAction(b.action)+" also runs "+String.Join(", ",shared.ToArray()));
                    }
                    if (layers.Add(b.button)) add(b.button+":"+ModifierKeyFlags.None,"advanced: "+DisplayAction(b.action));
                }
                foreach (var t in profile.axes)
                {
                    string first;
                    if (axes.TryGetValue(t.action,out first))
                        WarningRow(rows,t.action+": "+first+" overrides "+DeviceName(d));
                    else axes[t.action]=DeviceName(d);
                    add(t.element+":"+ModifierKeyFlags.None,t.action+" (tuned)");
                }
                foreach (var pair in uses)
                {
                    if (pair.Value.Count<2) continue;
                    var parts=pair.Key.Split(':');
                    string key=Label(d,int.Parse(parts[0]));
                    if (parts[1]!="None") key=parts[1]+" + "+key;
                    WarningRow(rows,DeviceName(d)+" / "+key+": "+String.Join(", ",pair.Value.ToArray()));
                }
            }
            if (rows.Count==0) rows.Add(r=>Caption(r,"No shared inputs found in active maps.",0,0,1,1));
        }

        void WarningRow(List<Action<RectTransform>> rows,string message)
        {
            rows.Add(r=>Caption(r,message,0,0,1,1).color=new Color(1,.8f,.55f));
        }

        static ControllerMap Defaults(Controller d,ControllerMap active)
        {
            return ReInput.mapping.GetControllerMapInstance(d,active.categoryId,active.layoutId);
        }

        void ResetSelected(string action)
        {
            Func<string,bool> match=name=>action==null ? ActionGroup(name)==category : name==action;
            var originalMap=map;
            var snap=new Snapshot();
            bool native=false;
            if (map!=null)
            {
                var defaults=Defaults(editing,map);
                foreach (var e in map.AllMaps)
                {
                    var a=ReInput.mapping.GetAction(e.actionId);
                    if (a!=null && a.userAssignable && match(a.name)) native=true;
                    else Append(snap,editing,e);
                }
                if (defaults!=null) foreach (var e in defaults.AllMaps)
                {
                    var a=ReInput.mapping.GetAction(e.actionId);
                    if (a!=null && a.userAssignable && match(a.name)) { Append(snap,editing,e); native=true; }
                }
                if (native && defaults==null) throw new InvalidDataException("No factory map for this layout.");
            }
            Edit(delegate {
                if (native) RestoreMap(originalMap,snap);
                ResetExtras(match);
            });
            if (native) SaveMap();
        }

        void ResetExtras(Func<string,bool> match)
        {
            var mods=ModMaps(editing);
            for (int i=0;i<Names.Count;i++)
            {
                if (!match(Names[i])) continue;
                if (i>AirbrakeSlot) { mods[i].inputs.Clear(); mods[i].Save(); continue; }
                int id=-1;
                if (i==AirbrakeSlot && editing is Keyboard)
                {
                    var key=((Keyboard)editing).GetElementIdentifierByKeyCode(KeyCode.Backslash);
                    if (key!=null) id=key.id;
                }
                AssignDirect(i,id);
                if (i<AirbrakeSlot) tapModes[editing][i].Value=false;
            }
            Current.buttons.RemoveAll(b=>match(b.action));
            Current.axes.RemoveAll(t=>match(t.action));
            if (match("Airbrake")) ResetBrakeSettings();
        }
        partial void SetBrakeGesture(Binding binding);
        partial void ResetBrakeSettings();
    }
}
