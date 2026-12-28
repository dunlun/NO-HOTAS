using System;
using System.Collections.Generic;
using Rewired;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace NoHotas
{
    public sealed partial class Plugin
    {
        int deviceCount;

        void Heading(Transform parent, string title, float x, float y, float width, float height, bool center=false)
        {
            var t = Caption(parent,title,x,y,width,height,center);
            t.font = headingFace;
            t.fontSizeMax = HeadingSize;
            t.fontSize = HeadingSize;
            t.fontStyle = FontStyles.Bold;
            t.characterSpacing = 1;
        }

        TextMeshProUGUI ButtonCell(Transform parent, string title, float x, float y, float width,
            float height, Action run, bool selected=false, bool importButton=false)
        {
            var cell = Box(parent,"Button",x,y,width,height);
            // Configure the full idle state before Unity's first Selectable.OnEnable.
            // Even a reset to an untinted graphic cannot draw brighter than hover.
            cell.gameObject.SetActive(false);
            const float hover = .62f;
            var bg = RoundedSurface(cell,hover);
            bg.raycastTarget = true;
            var b = cell.gameObject.AddComponent<Button>();
            b.targetGraphic = bg;
            var colors = b.colors;
            float idle = (selected ? .30f : .46f)/hover;
            colors.normalColor = new Color(idle,idle,idle);
            colors.highlightedColor = Color.white;
            colors.selectedColor = colors.normalColor;
            colors.pressedColor = new Color(.42f,.42f,.42f);
            colors.fadeDuration = 0;
            b.colors = colors;
            b.onClick.AddListener(delegate {
                if (!page || !b.isActiveAndEnabled) return;
                if (!importButton) confirmImport=false;
                try { run(); }
                catch (Exception ex) { Logger.LogError(ex); status=ex.Message; }
                dirty = true;
            });
            var label = Caption(cell,title,0,0,1,1,true);
            label.font = buttonFace;
            cell.gameObject.SetActive(true);
            return label;
        }

        void BuildPage(RectTransform root)
        {
            for (int i=root.childCount-1; i>=0; i--) Destroy(root.GetChild(i).gameObject);
            PrepareFont();
            Surface(root,.21f);
            list = null;
            ButtonCell(root,"Done",.02f,.02f,.14f,.06f,delegate {
                var menu = page.GetComponentInParent<SettingsMenu>();
                if (menu && controlsTab) menu.OpenMenu(controlsTab);
            });
            Heading(root,"HOTAS",.17f,.02f,.11f,.06f);
            ButtonCell(root,"Undo",.28f,.02f,.13f,.06f,()=>UndoClick(false));
            ButtonCell(root,"Redo",.41f,.02f,.13f,.06f,()=>UndoClick(true));
            Heading(root,"Search",.55f,.02f,.10f,.06f,true);
            var search = Box(root,"Search",.65f,.02f,.33f,.06f);
            search.gameObject.SetActive(false);
            var bg = RoundedSurface(search,.30f);
            var viewport = Box(search,"Viewport",.01f,0,.98f,1);
            viewport.gameObject.AddComponent<RectMask2D>();
            var text = Caption(viewport,"",0,0,1,1);
            Fill(text.rectTransform);
            text.enableAutoSizing = false;
            text.fontSize = BodySize;
            searchInput = search.gameObject.AddComponent<TMP_InputField>();
            searchInput.textViewport = viewport;
            searchInput.targetGraphic = bg;
            searchInput.textComponent = text;
            searchInput.pointSize = BodySize;
            searchInput.richText = false;
            searchInput.onValueChanged.AddListener(s => { filter=s; scrollTop=0; dirty=true; });
            search.gameObject.SetActive(true);
            body = Box(root,"Bindings",.018f,.085f,.964f,.905f);
        }

        void RefreshPage()
        {
            int count = available.Count;
            if (layoutSize != body.rect.size || deviceCount != count)
            {
                layoutSize = body.rect.size;
                deviceCount = count;
                dirty = true;
            }
            if (dirty)
            {
                dirty = false;
                live.Clear();
                if (list) list.StopMovement();
                list = null;
                for (int i=body.childCount-1; i>=0; i--)
                {
                    var child = body.GetChild(i).gameObject;
                    child.SetActive(false);
                    Destroy(child);
                }
                searchInput.interactable = !listening && !advanced;
                if (editing == null) Heading(body,"Waiting for input devices...",0,0,1,.09f);
                else if (listening) CaptureView();
                else if (advanced) AdvancedView();
                else Browse();
            }
            else if (list) scrollTop = Mathf.Max(0,list.content.anchoredPosition.y);
            foreach (var update in live) update();
        }

        void CaptureView()
        {
            var source=captureDevice??editing;
            Heading(body,"Editing:  " + DeviceName(source),0,0,1,.06f);
            Heading(body,DisplayAction(picking!=null ? pickTitle : direct>=0 ? Names[direct] : target.name),0,.12f,1,.07f);
            if (direct>=0 && direct==brakeHudSlot)
                Caption(body,"Show or hide the airbrake gauge in flight. Deployment stays unchanged.",0,.61f,1,.07f);
            else if (editing is Keyboard && direct>AirbrakeSlot)
                Caption(body,"Additional key. The mod's own shortcut stays active: "+modKeys[direct-AirbrakeSlot-1],
                    0,.61f,1,.07f);
            ButtonCell(body,"Cancel",0,.82f,.17f,.07f,Cancel);
            if (candidate<0)
            {
                var message = Caption(body,"",0,.21f,1,.07f);
                live.Add(() => message.text = (source is Keyboard ? (direct<0 || direct>AirbrakeSlot ? "Press a key or shortcut" : "Press a single key") :
                    axis ? "Move an axis" : "Press a controller button") +
                    "   (" + Mathf.CeilToInt(deadline-Time.unscaledTime) + " s)");
                return;
            }
            Caption(body,editing is Keyboard ? Keyboard.GetKeyName(((Keyboard)editing).GetKeyCodeById(candidate),modifiers)
                : Label(editing,candidate),0,.21f,.45f,.07f);
            if (axis)
            {
                var reading = Caption(body,"",.46f,.21f,.16f,.07f,true);
                live.Add(() => reading.text = (Analog.GetAxisById(candidate)*(invert ? -1 : 1)).ToString("F2"));
                ButtonCell(body,invert ? "Inverted" : "Invert",.63f,.21f,.16f,.07f,() => invert=!invert,invert);
            }
            else if (target!=null && target.type==InputActionType.Axis)
            {
                ButtonCell(body,"Negative (-)",.46f,.21f,.2f,.07f,() => direction=Pole.Negative,direction==Pole.Negative);
                ButtonCell(body,"Positive (+)",.67f,.21f,.2f,.07f,() => direction=Pole.Positive,direction==Pole.Positive);
            }
            if (conflicts.Length>0)
                Caption(body,"Already used by: " + conflicts + (direct>=0 && direct<=AirbrakeSlot ? ". Duplicate direct buttons move." : ". Apply anyway keeps existing uses."),
                    0,.31f,1,.13f).color = new Color(1,.8f,.55f);
            ButtonCell(body,conflicts.Length==0 ? "Apply" : "Apply anyway",.18f,.82f,.22f,.07f,Apply);
            if (conflicts.Length>0)
                ButtonCell(body,"Replace in this map + direct",.41f,.82f,.44f,.07f,()=>CommitBinding(true));
        }

        static string DeviceName(Controller device)
        {
            return device is Keyboard ? "Keyboard" : device.name;
        }

        void Browse()
        {
            Heading(body,"Editing:  " + DeviceName(editing),0,0,.49f,.048f);
            if (available.Count>1) Heading(body,"Input devices:",.51f,0,.49f,.048f);
            if (map != null)
                ButtonCell(body,ReInput.mapping.GetMapCategory(map.categoryId).name + " / " + map.layoutId +
                    (map.enabled ? "   active" : "   inactive") + "   >",0,.05f,.31f,.063f,delegate {
                    var maps = Maps;
                    map = maps[(maps.IndexOf(map)+1)%maps.Count];
                    undo.Clear(); redo.Clear();
                    scrollTop = 0;
                });
            if (available.Count>3)
                ButtonCell(body,"Next device",.32f,.05f,.17f,.063f,() => Select(available[(available.IndexOf(editing)+1)%available.Count]));
            float width = .49f/Mathf.Min(3,available.Count);
            for (int i=0; available.Count>1 && i<Math.Min(available.Count,3); i++)
            {
                var device = i==2 && available.IndexOf(editing)>2 ? editing : available[i];
                ButtonCell(body,DeviceName(device),.51f+i*width,.05f,Mathf.Min(.27f,width),.063f,
                    () => Select(device),device==editing);
            }
            ButtonCell(body,"Advanced",0,.115f,.25f,.055f,()=>{advanced=true; scrollTop=0; status="Setup tools: full backup, conflicts and resets.";});
            Caption(body,failed ? "Direct controls unavailable. See BepInEx log." :
                filter.Length>0 ? "Searching all categories" :
                map==null ? "No controller map. Configure it in Controls." : status,.26f,.12f,.74f,.046f);
            for (int i=0; i<Categories.Length; i++)
            {
                int group = i;
                float step = 1f / Categories.Length;
                ButtonCell(body,Categories[i],i*step,.17f,step,.064f,delegate {
                    category = group;
                    scrollTop = 0;
                    filter = "";
                    searchInput.SetTextWithoutNotify("");
                },category==i && filter.Length==0);
            }
            Heading(body,"Actions",0,.244f,.23f,.055f);
            ButtonCell(body,"Setup tools",.23f,.244f,.16f,.055f,()=>{advanced=tools=true;scrollTop=0;status="Export before changing your setup.";});
            Heading(body,DeviceName(editing)+" binding",.39f,.244f,.34f,.055f,true);
            Heading(body,"Options",.73f,.244f,.24f,.055f,true);
            var rows = new List<Action<RectTransform>>();
            if (filter.Length==0)
                rows.Add(r => Heading(r,category==0 ? "Countermeasures" : Categories[category]+" Controls",0,0,1,1));
            if (airbrakesReady && (category==1 || filter.Length>0) && Match(Names[AirbrakeSlot]))
                rows.Add(r => DirectRow(r,AirbrakeSlot));
            if (category==1 || category==6 || filter.Length>0)
                for (int i=AirbrakeSlot+1; i<Names.Count; i++)
                {
                    int slot = i;
                    if (filter.Length==0 ? ActionGroup(Names[i])!=category : !Match(Names[i])) continue;
                    var inputs=ModMaps(editing)[slot].inputs;
                    if (inputs.Count==0) rows.Add(r=>ModRow(r,slot,null));
                    foreach (var item in inputs)
                    {
                        var input=item;
                        rows.Add(r=>ModRow(r,slot,input));
                    }
                }
            for (int i=0; i<(cno==null ? 3 : AirbrakeSlot) && !failed; i++)
            {
                int slot = i;
                if ((category==0 || filter.Length>0) && Match(Names[i])) rows.Add(r => DirectRow(r,slot));
            }
            if (map != null) foreach (var item in ReInput.mapping.UserAssignableActions)
            {
                var action = item;
                if (filter.Length==0 ? Group(action.name)!=category : !Match(action.name)) continue;
                int start = rows.Count;
                foreach (var binding in map.AllMaps)
                {
                    var e = binding;
                    if (e.actionId==action.id) rows.Add(r => GameRow(r,action,e));
                }
                if (start==rows.Count) rows.Add(r => GameRow(r,action,null));
            }
            foreach (var item in Current.buttons)
            {
                var b=item;
                if (filter.Length==0 ? ActionGroup(b.action)!=category : !Match(b.action)) continue;
                rows.Add(r=>GestureRow(r,b));
            }
            if (rows.Count==0) Caption(body,"No matches",0,.32f,1,.08f);
            else Table(rows);
        }

        void Table(List<Action<RectTransform>> rows)
        {
            var view = Box(body,"Actions",0,.30f,.97f,.69f);
            Surface(view,.21f);
            view.gameObject.AddComponent<RectMask2D>();
            var content = Box(view,"Rows",0,0,1,1);
            content.anchorMin = new Vector2(0,1);
            content.anchorMax = Vector2.one;
            content.pivot = new Vector2(.5f,1);
            float pitch = Mathf.Clamp(layoutSize.y*.058f,34,52);
            float height = rows.Count*pitch;
            content.sizeDelta = new Vector2(0,height);
            scrollTop = Mathf.Clamp(scrollTop,0,Mathf.Max(0,height-view.rect.height));
            content.anchoredPosition = new Vector2(0,scrollTop);
            for (int i=0; i<rows.Count; i++)
            {
                var row = Box(content,"Row",0,(float)i/rows.Count,1,1f/rows.Count);
                row.offsetMin = row.offsetMax = Vector2.zero;
                rows[i](row);
            }
            list = view.gameObject.AddComponent<ScrollRect>();
            list.viewport = view;
            list.content = content;
            list.horizontal = false;
            list.movementType = ScrollRect.MovementType.Clamped;
            list.scrollSensitivity = pitch*2;
            if (height<=view.rect.height) return;
            var track = Box(body,"Scroll",.97f,.30f,.03f,.69f);
            Surface(track,.16f);
            var handle = Box(track,"Handle",0,0,1,1);
            Fill(handle);
            var graphic = RoundedSurface(handle,.49f);
            var bar = track.gameObject.AddComponent<Scrollbar>();
            bar.direction = Scrollbar.Direction.BottomToTop;
            bar.handleRect = handle;
            bar.targetGraphic = graphic;
            list.verticalScrollbar = bar;
        }

        void DirectRow(RectTransform r, int slot)
        {
            Buttons(editing);
            var mode = tapModes[editing][slot];
            int id = DirectId(editing,slot);
            Caption(r,Names[slot],0,0,.40f,1);
            ModeButton(r,Names[slot],id,()=>AssignDirect(slot,-1),.655f,.095f);
            string name = Label(editing,id);
            var state = ButtonCell(r,name,.40f,0,.255f,1,() => StartCapture(null,slot));
            if (slot==AirbrakeSlot)
            {
                var profile=Current;
                ButtonCell(r,profile.toggleBrake ? "Toggle" : "Hold",.75f,0,.125f,1,
                    ()=>Edit(()=>profile.toggleBrake=!profile.toggleBrake),profile.toggleBrake);
            }
            else ButtonCell(r,mode.Value ? "Tap" : "Hold",.75f,0,.125f,1,delegate {
                Remember(SnapshotNow());
                mode.Value = !mode.Value;
                status = Names[slot] + (mode.Value ? ": one short pulse per press." : ": deploy while held.");
            });
            if (id<0) return;
            live.Add(() => state.text = editing.GetButtonIndexById(id)>=0 && editing.GetButtonById(id) ? name+"  ON" : name);
            ButtonCell(r,"Remove",.875f,0,.125f,1,() => { Remember(SnapshotNow()); AssignDirect(slot,-1); status=Names[slot]+" removed."; });
        }

        void ModRow(RectTransform r,int slot,ModInput input)
        {
            Caption(r,DisplayAction(Names[slot]),0,0,.40f,1);
            Action add=()=>StartCapture(null,slot);
            if (input==null)
            {
                ButtonCell(r,editing is Keyboard ? "+ Key" : "+ Button",.40f,0,.35f,1,add);
                ModeButton(r,Names[slot],-1,null);
                return;
            }
            var keyboard=editing as Keyboard;
            string name=keyboard!=null && keyboard.GetButtonIndexById(input.id)>=0
                ? Keyboard.GetKeyName(keyboard.GetKeyCodeById(input.id),input.flags) : Label(editing,input.id);
            var value=ButtonCell(r,name,.40f,0,.28f,1,delegate {
                StartCapture(null,slot);
                replacingMod=input;
            });
            live.Add(()=>value.text=name+(input.Active(editing,true) ? "  ON" : ""));
            ButtonCell(r,"+",.68f,0,.07f,1,add);
            if (input.flags==ModifierKeyFlags.None)
                ModeButton(r,Names[slot],input.id,delegate {
                    var row=ModMaps(editing)[slot];
                    if (!row.inputs.Remove(input)) throw new InvalidOperationException("Binding changed");
                    row.Save();
                });
            else ModeButton(r,Names[slot],-1,null);
            ButtonCell(r,"Remove",.875f,0,.125f,1,delegate {
                var row=ModMaps(editing)[slot];
                var before=SnapshotNow();
                if (!row.inputs.Remove(input)) return;
                row.Save();
                Remember(before);
                status=DisplayAction(Names[slot])+" binding removed.";
            });
        }

        static string BindingName(Controller device,ActionElementMap e)
        {
            string name = device is Keyboard ? Keyboard.GetKeyName(e.keyCode,e.modifierKeyFlags) : e.elementIdentifierName;
            var action = ReInput.mapping.GetAction(e.actionId);
            if (action!=null && action.type==InputActionType.Axis && e.elementType==ControllerElementType.Button)
                name += e.axisContribution==Pole.Negative ? " (-)" : " (+)";
            return name;
        }

        void GameRow(RectTransform r, InputAction action, ActionElementMap e)
        {
            Caption(r,action.name,0,0,.40f,1);
            if (e==null)
            {
                ButtonCell(r,editing is Keyboard ? "+ Key" : action.type==InputActionType.Axis ? "+ Axis" : "+ Button",.40f,0,.35f,1,
                    () => StartCapture(action,-1));
                ModeButton(r,action.name,-1,null);
                return;
            }
            bool analog = e.elementType==ControllerElementType.Axis;
            string name = BindingName(editing,e);
            var value = ButtonCell(r,name,.40f,0,.28f,1,() => StartCapture(action,-1,e));
            live.Add(() => value.text = name + (analog ? "  "+Analog.GetAxisById(e.elementIdentifierId).ToString("F2") :
                editing.GetButtonById(e.elementIdentifierId) ? "  ON" : ""));
            ButtonCell(r,"+",.68f,0,.07f,1,() => StartCapture(action,-1));
            if (analog) ButtonCell(r,e.invert ? "Inverted" : "Invert",.75f,0,.125f,1,
                delegate { Remember(SnapshotNow()); e.invert=!e.invert; SaveMap(); },e.invert);
            else if (e.modifierKeyFlags==ModifierKeyFlags.None)
                ModeButton(r,action.name,e.elementIdentifierId,delegate {
                    if (!map.DeleteElementMap(e.id)) throw new InvalidOperationException("Binding changed");
                });
            else ModeButton(r,action.name,-1,null);
            ButtonCell(r,"Remove",.875f,0,.125f,1,delegate { var s=SnapshotNow(); if (map.DeleteElementMap(e.id)) { Remember(s); SaveMap(); } });
        }
    }
}
