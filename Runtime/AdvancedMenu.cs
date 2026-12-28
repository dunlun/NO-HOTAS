using System;
using System.Collections.Generic;
using System.IO;
using Rewired;
using UnityEngine;

namespace NoHotas
{
    public sealed partial class Plugin
    {
        bool advanced, monitor, confirmImport;
        Binding draft, original;
        AxisTune tune;
        Action<int> picking;
        string pickTitle;
        Action convert;
        bool fromTable,tools;
        string confirmation;

        void LeaveAdvanced()
        {
            advanced=monitor=confirmImport=false;
            tools=fromTable=false;
            confirmation=null;
            convert=null;
            draft=original=null;
            tune=null;
            scrollTop=0;
        }

        void UndoClick(bool forward)
        {
            if (editing!=null && !listening && draft==null && tune==null)
            {
                confirmImport=false;
                History(forward);
            }
        }

        void Edit(Action change)
        {
            var before=SnapshotNow();
            try
            {
                change();
                ParseBook(JsonUtility.ToJson(Book(editing)),editing,false);
                Store();
                Remember(before);
                status="Saved.";
            }
            catch { Restore(before); throw; }
        }

        void Pick(string title,bool analog,Action<int> accept)
        {
            StartCapture(null,0);
            picking=accept;
            pickTitle=title;
            axis=analog;
            if (!axis) return;
            baseline=new float[Analog.AxisElementIdentifiers.Count];
            for (int i=0;i<baseline.Length;i++) baseline[i]=Analog.GetAxisById(Analog.AxisElementIdentifiers[i].id);
        }

        List<string> Uses(int id) { return Uses(editing,id); }
        List<string> Uses(Controller device,int id)
        {
            var names=new List<string>();
            foreach (var m in Pilot.controllers.maps.GetMaps(device))
                foreach (var e in m.AllMaps)
                    if (e.elementIdentifierId==id) names.Add(ActionName(e.actionId));
            for (int i=0;i<=AirbrakeSlot;i++)
                if (DirectId(device,i)==id) names.Add(Names[i]);
            var mods=ModMaps(device);
            for (int i=AirbrakeSlot+1;i<mods.Length;i++)
                foreach (var input in mods[i].inputs)
                    if (input.id==id) names.Add(DisplayAction(Names[i])+(input.flags==ModifierKeyFlags.None ? "" : " ("+input.flags+")"));
            return names;
        }

        void Find(int id)
        {
            var names=Uses(id);
            AddAdvancedUses(names,id);
            foreach (var t in Current.axes) if (t.element==id) names.Add(t.action+" (tuned)");
            status=Label(editing,id)+": "+(names.Count==0 ? "unused" : String.Join(", ",names.ToArray()));
        }

        void AdvancedView()
        {
            var book=Book(editing);
            var setup=Current;
            Heading(body,DeviceName(editing)+"   /   "+(scope=="" ? "Default" : scope),0,0,.78f,.06f);
            ButtonCell(body,"Back",.79f,0,.21f,.06f,delegate {
                if (fromTable) ReturnToTable();
                else if (draft!=null || tune!=null || monitor || tools) { draft=original=null; tune=null; monitor=tools=false; confirmation=null; }
                else LeaveAdvanced();
            });
            Caption(body,pilotHooks ? status : "Advanced input unavailable. Check BepInEx log.",0,.065f,1,.065f);
            if (draft!=null) { ButtonEditor(); return; }
            if (tune!=null) { AxisEditor(); return; }
            if (tools) { ToolsView(); return; }
            ButtonCell(body,"Profile >",0,.14f,.18f,.07f,delegate {
                scope=book.items[(book.items.IndexOf(setup)+1)%book.items.Count].aircraft;
                scrollTop=0;
            });
            ButtonCell(body,"Use aircraft",.18f,.14f,.22f,.07f,delegate {
                Aircraft a;
                string model=GameManager.GetLocalAircraft(out a) ? Model(a) : "";
                if (String.IsNullOrEmpty(model)) { status="Enter an aircraft first."; return; }
                if (book.For(model).aircraft!=model)
                    Edit(delegate {
                        var copy=JsonUtility.FromJson<Setup>(JsonUtility.ToJson(book.items[0]));
                        copy.aircraft=model;
                        book.items.Add(copy);
                    });
                scope=model;
                status="Aircraft profile selected.";
            });
            if (scope!="") ButtonCell(body,"Delete",.4f,.14f,.16f,.07f,()=>Edit(()=>{book.items.Remove(setup); scope="";}));
            ButtonCell(body,"Export",.56f,.14f,.19f,.07f,delegate {
                if (File.Exists(TransferPath)) File.Copy(TransferPath,TransferPath+".bak",true);
                File.WriteAllText(TransferPath,JsonUtility.ToJson(book,true));
                status="Exported to BepInEx/config/"+Path.GetFileName(TransferPath);
            });
            ButtonCell(body,confirmImport ? "Replace profiles?" : "Import",.75f,.14f,.25f,.07f,delegate {
                if (!confirmImport) { confirmImport=true; status="Click again to import "+Path.GetFileName(TransferPath); return; }
                confirmImport=false;
                if (new FileInfo(TransferPath).Length>524288) throw new InvalidDataException("Profile too large");
                var imported=ParseBook(File.ReadAllText(TransferPath),editing,true);
                Edit(()=>{books[editing]=imported; scope="";});
            },importButton:true);
            ButtonCell(body,monitor ? "Bindings" : "Monitor",0,.215f,.24f,.07f,()=>{monitor=!monitor; scrollTop=0;});
            ButtonCell(body,"Find button",.24f,.215f,.24f,.07f,()=>Pick("Find button",false,Find));
            if (editing is Joystick) ButtonCell(body,"Find axis",.48f,.215f,.24f,.07f,()=>Pick("Find axis",true,Find));
            ButtonCell(body,"Setup tools",.72f,.215f,.28f,.07f,()=>{tools=true;scrollTop=0;});
            var rows=new List<Action<RectTransform>>();
            if (monitor)
            {
                if (editing is Joystick) foreach (var axisId in Analog.AxisElementIdentifiers)
                    MonitorRow(rows,axisId.id);
                MonitorButtons(rows);
            }
            else
            {
                if (airbrakesReady) rows.Add(r=>{
                    Caption(r,"Airbrake button",0,0,.32f,1);
                    ButtonCell(r,setup.toggleBrake ? "Toggle" : "Hold",.32f,0,.18f,1,
                        ()=>Edit(()=>setup.toggleBrake=!setup.toggleBrake),setup.toggleBrake);
                    if (editing is Keyboard)
                    {
                        ButtonCell(r,setup.landingBrake ? "Landing: Auto" : "Landing: Manual",.5f,0,.3f,1,
                            ()=>Edit(()=>setup.landingBrake=!setup.landingBrake),setup.landingBrake);
                        ButtonCell(r,setup.hideBrake ? "HUD: Off" : "HUD: On",.8f,0,.2f,1,
                            ()=>Edit(()=>setup.hideBrake=!setup.hideBrake),!setup.hideBrake);
                    }
                    else Caption(r,"Landing and HUD: Keyboard profile",.5f,0,.5f,1,true);
                });
                if (editing is Joystick) foreach (var item in FlightAxes)
                {
                    string name=item;
                    if (name=="Airbrake" && !airbrakesReady) continue;
                    var t=setup.axes.Find(x=>x.action==name);
                    rows.Add(r=>{
                        Caption(r,name,0,0,.32f,1);
                        ButtonCell(r,t==null ? "Tune axis" : Label(editing,t.element),.32f,0,.48f,1,()=>{
                            tune=t==null ? new AxisTune {action=name} : JsonUtility.FromJson<AxisTune>(JsonUtility.ToJson(t));
                            status=name=="Airbrake" ? "Full travel: -1 closed, +1 open. Use Invert to reverse." :
                                "Tuning overrides this pilot axis. Relative throttle bypasses tuning.";
                            foreach (var other in available)
                                if (other!=editing && other is Joystick && Book(other).For(scope).axes.Exists(a=>a.action==name))
                                    status="Also tuned on "+DeviceName(other)+". First connected controller wins.";
                        });
                        if (t!=null) ButtonCell(r,"Remove",.8f,0,.2f,1,()=>Edit(()=>setup.axes.Remove(t)));
                    });
                }
                foreach (var item in setup.buttons)
                {
                    var b=item;
                    rows.Add(r=>{
                        Caption(r,DisplayAction(b.action)+" / "+b.gesture,0,0,.32f,1);
                        ButtonCell(r,ChordLabel(b),.32f,0,.48f,1,
                            ()=>{original=b; draft=JsonUtility.FromJson<Binding>(JsonUtility.ToJson(b));});
                        ButtonCell(r,"Remove",.8f,0,.2f,1,()=>Edit(()=>setup.buttons.Remove(b)));
                    });
                }
                var actions=new List<string>(FlightButtons);
                actions.AddRange(Names);
                if (cno==null) actions.Remove("Decoys");
                foreach (var item in actions)
                {
                    string name=item;
                    rows.Add(r=>{
                        Caption(r,DisplayAction(name),0,0,.55f,1);
                        ButtonCell(r,"+ Advanced binding",.55f,0,.45f,1,delegate {
                            draft=new Binding {action=name};
                            status="Choose a button, then select the device for the optional modifier.";
                            Pick(name,false,id=>draft.button=id);
                        });
                    });
                }
            }
            Table(rows);
        }

        void MonitorRow(List<Action<RectTransform>> rows,int id)
        {
            rows.Add(r=>{
                ButtonCell(r,Label(editing,id),0,0,.4f,1,()=>Find(id));
                var track=Box(r,"Axis travel",.4f,.24f,.43f,.52f);
                Surface(track,.14f);
                var bar=Box(track,"Value",0,0,1,1);
                bar.offsetMin=bar.offsetMax=Vector2.zero;
                Surface(bar,.7f);
                var text=Caption(r,"",.83f,0,.17f,1,true);
                live.Add(()=>{
                    float v=Analog.GetAxisById(id);
                    bar.anchorMax=new Vector2(Mathf.Clamp01((v+1)*.5f),1);
                    text.text=v.ToString("F3");
                });
            });
        }

        void ButtonEditor()
        {
            var source=ShiftSource(editing,draft);
            Heading(body,DisplayAction(draft.action),0,.15f,.43f,.07f);
            ButtonCell(body,"Modifier device: "+(source==null ? "Offline" : DeviceName(source))+" >",.43f,.15f,.57f,.07f,delegate {
                var next=available[(available.IndexOf(source)+1)%available.Count];
                draft.shiftDevice=next==editing ? "" : DeviceKey(next);
                draft.shift=-1;
            });
            ButtonCell(body,"Button: "+Label(editing,draft.button),0,.24f,.43f,.08f,()=>Pick("Button",false,id=>draft.button=id));
            if (source!=null) ButtonCell(body,"Modifier: "+Label(source,draft.shift),.43f,.24f,.42f,.08f,delegate {
                Pick("Modifier",false,id=>draft.shift=id);
                captureDevice=source;
            });
            ButtonCell(body,"Clear",.85f,.24f,.15f,.08f,()=>{draft.shift=-1;draft.shiftDevice="";});
            int i=0;
            foreach (Gesture item in Enum.GetValues(typeof(Gesture)))
            {
                Gesture g=item;
                if (!AllowedMode(draft.action,g)) continue;
                ButtonCell(body,g.ToString(),i%4*.25f,.34f+i/4*.08f,.25f,.08f,()=>draft.gesture=g,draft.gesture==g);
                i++;
            }
            Caption(body,"SwitchOn fires on press, SwitchOff on release. Long: 0.5 s. Double: within 0.3 s.",0,.51f,1,.07f);
            if (source==null || draft.button<0 || (source==editing && draft.button==draft.shift)) { Caption(body,"Choose a connected device and distinct main button.",0,.6f,1,.07f); return; }
            var uses=Uses(draft.button);
            if (convert!=null) uses.Remove(DisplayAction(draft.action));
            if (draft.shift>=0) uses.AddRange(Uses(source,draft.shift));
            if (uses.Count>0) Caption(body,"Also active (shared): "+String.Join(", ",uses.ToArray()),0,.6f,1,.09f).color=Color.yellow;
            var collisions=Current.buttons.FindAll(b=>b!=original && draft.SameInput(b));
            if (collisions.Count>0) Caption(body,"Replaces: "+String.Join(", ",collisions.ConvertAll(b=>DisplayAction(b.action)).ToArray()),0,.71f,1,.08f);
            ButtonCell(body,collisions.Count==0 ? "Apply" : "Replace advanced",0,.82f,.35f,.08f,delegate {
                Edit(delegate {
                    foreach (var b in collisions) Current.buttons.Remove(b);
                    Current.buttons.Remove(original);
                    if (draft.shift<0) draft.shiftDevice="";
                    Current.buttons.Add(draft);
                    if (convert!=null) convert();
                });
                if (convert!=null && map!=null && !Names.Contains(draft.action)) SaveMap();
                original=draft=null;
                if (fromTable) ReturnToTable();
            });
        }

        void Adjust(string name,float y,int value,int min,int max,Action<int> set)
        {
            Caption(body,name,0,y,.23f,.075f);
            ButtonCell(body,"-",.23f,y,.08f,.075f,()=>set(Math.Max(min,value-5)));
            Caption(body,value+"%",.31f,y,.12f,.075f,true);
            ButtonCell(body,"+",.43f,y,.08f,.075f,()=>set(Math.Min(max,value+5)));
        }

        void AxisEditor()
        {
            ButtonCell(body,tune.action+": "+Label(editing,tune.element),0,.15f,.51f,.08f,()=>Pick(tune.action,true,id=>tune.element=id));
            ButtonCell(body,tune.invert ? "Inverted" : "Invert",.53f,.15f,.22f,.08f,()=>tune.invert=!tune.invert,tune.invert);
            ButtonCell(body,"Reset",.76f,.15f,.24f,.08f,()=>tune=new AxisTune {action=tune.action,element=tune.element});
            Adjust("Deadzone",.26f,tune.dead,0,40,v=>tune.dead=v);
            Adjust("Saturation",.34f,tune.saturation,50,100,v=>tune.saturation=v);
            Adjust("Gain",.42f,tune.gain,25,150,v=>tune.gain=v);
            Adjust("Curve",.50f,tune.curve,-75,100,v=>tune.curve=v);
            if (tune.action=="Throttle")
            {
                Adjust("Idle",.58f,tune.idle,0,40,v=>tune.idle=v);
                Adjust("Full power",.66f,tune.burner,55,100,v=>tune.burner=v);
            }
            var graph=Box(body,"Response",.54f,.26f,.45f,.48f);
            Surface(graph,.14f);
            bool signed=PlayerSettings.throttleUseNegative;
            for (int i=0;i<=64;i++)
            {
                float x=i/64f;
                var dot=Box(graph,"Point",x,0,0,0);
                dot.sizeDelta=new Vector2(4,4);
                dot.anchoredPosition=Vector2.zero;
                float output=tune.Output(x*2-1,signed);
                dot.anchorMin=dot.anchorMax=new Vector2(x,tune.action=="Airbrake" ? output : .5f+.5f*output);
                Surface(dot,.75f);
            }
            if (tune.element<0 || Analog.GetAxisIndexById(tune.element)<0) return;
            var marker=Box(graph,"Live",0,0,0,0);
            marker.sizeDelta=new Vector2(9,9);
            marker.anchoredPosition=Vector2.zero;
            Surface(marker,1).color=Color.yellow;
            var label=Caption(body,"",.53f,.76f,.47f,.08f,true);
            live.Add(()=>{
                float input=Analog.GetAxisById(tune.element), output=tune.Output(input,signed);
                marker.anchorMin=marker.anchorMax=new Vector2(.5f+.5f*input,tune.action=="Airbrake" ? output : .5f+.5f*output);
                label.text="Input "+input.ToString("F2")+"   Output "+output.ToString("F2");
            });
            ButtonCell(body,"Apply override",0,.82f,.4f,.08f,delegate {
                Edit(()=>{Current.axes.RemoveAll(t=>t.action==tune.action); Current.axes.Add(tune);});
                tune=null;
            });
        }
    }
}
